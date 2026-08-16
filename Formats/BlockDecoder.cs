using System;

namespace NamcoLumenViewaaa.Formats;

public static class BlockDecoder
{

    private static uint Pack(int r, int g, int b, int a)
        => (uint)((a << 24) | (r << 16) | (g << 8) | b);

    private static (int r, int g, int b) Rgb565(int c)
    {
        int r = ((c >> 11) & 0x1F) * 255 / 31;
        int g = ((c >> 5) & 0x3F) * 255 / 63;
        int b = (c & 0x1F) * 255 / 31;
        return (r, g, b);
    }


    private static void DecodeColorBlock(ReadOnlySpan<byte> block, Span<uint> pix16, bool bc1PunchThrough)
    {
        int c0 = block[0] | (block[1] << 8);
        int c1 = block[2] | (block[3] << 8);
        uint bits = (uint)(block[4] | (block[5] << 8) | (block[6] << 16) | (block[7] << 24));

        var (r0, g0, b0) = Rgb565(c0);
        var (r1, g1, b1) = Rgb565(c1);

        Span<uint> pal = stackalloc uint[4];
        pal[0] = Pack(r0, g0, b0, 255);
        pal[1] = Pack(r1, g1, b1, 255);
        if (c0 > c1)
        {
            pal[2] = Pack((2 * r0 + r1) / 3, (2 * g0 + g1) / 3, (2 * b0 + b1) / 3, 255);
            pal[3] = Pack((r0 + 2 * r1) / 3, (g0 + 2 * g1) / 3, (b0 + 2 * b1) / 3, 255);
        }
        else
        {
            pal[2] = Pack((r0 + r1) / 2, (g0 + g1) / 2, (b0 + b1) / 2, 255);
            pal[3] = bc1PunchThrough ? 0u : Pack(0, 0, 0, 255);
        }

        for (int i = 0; i < 16; i++)
            pix16[i] = pal[(int)((bits >> (2 * i)) & 3)];
    }

    private static void DecodeSmoothAlphaBlock(ReadOnlySpan<byte> block, Span<byte> alpha16)
    {
        int a0 = block[0], a1 = block[1];
        ulong bits = 0;
        for (int i = 0; i < 6; i++)
            bits |= (ulong)block[2 + i] << (8 * i);

        Span<int> table = stackalloc int[8];
        table[0] = a0; table[1] = a1;
        if (a0 > a1)
        {
            for (int i = 1; i < 7; i++)
                table[i + 1] = ((7 - i) * a0 + i * a1) / 7;
        }
        else
        {
            for (int i = 1; i < 5; i++)
                table[i + 1] = ((5 - i) * a0 + i * a1) / 5;
            table[6] = 0; table[7] = 255;
        }
        for (int i = 0; i < 16; i++)
            alpha16[i] = (byte)table[(int)((bits >> (3 * i)) & 7)];
    }

    private static void WriteBlock(uint[] outPix, Span<uint> pix16, int bx, int by, int width, int height)
    {
        for (int py = 0; py < 4; py++)
        {
            int y = by * 4 + py;
            if (y >= height) break;
            for (int px = 0; px < 4; px++)
            {
                int x = bx * 4 + px;
                if (x >= width) continue;
                outPix[y * width + x] = pix16[py * 4 + px];
            }
        }
    }

    private static void ForEachBlockRow(int bh, Action<int> row)
    {
        if (bh >= 8)
            System.Threading.Tasks.Parallel.For(0, bh, row);
        else
            for (int by = 0; by < bh; by++) row(by);
    }

    public static uint[] DecodeBc1(byte[] data, int offset, int length, int width, int height)
    {
        int bw = (width + 3) / 4, bh = (height + 3) / 4;
        var outPix = new uint[width * height];
        ForEachBlockRow(bh, by =>
        {
            Span<uint> pix = stackalloc uint[16];
            int off = offset + by * bw * 8;
            for (int bx = 0; bx < bw; bx++, off += 8)
            {
                if (off + 8 > offset + length) return;
                DecodeColorBlock(data.AsSpan(off, 8), pix, bc1PunchThrough: true);
                WriteBlock(outPix, pix, bx, by, width, height);
            }
        });
        return outPix;
    }

    public static uint[] DecodeBc2(byte[] data, int offset, int length, int width, int height)
    {
        int bw = (width + 3) / 4, bh = (height + 3) / 4;
        var outPix = new uint[width * height];
        ForEachBlockRow(bh, by =>
        {
            Span<uint> pix = stackalloc uint[16];
            int off = offset + by * bw * 16;
            for (int bx = 0; bx < bw; bx++, off += 16)
            {
                if (off + 16 > offset + length) return;
                var block = data.AsSpan(off, 16);
                DecodeColorBlock(block.Slice(8, 8), pix, bc1PunchThrough: false);
                ulong abits = 0;
                for (int i = 0; i < 8; i++)
                    abits |= (ulong)block[i] << (8 * i);
                for (int i = 0; i < 16; i++)
                {
                    int a4 = (int)((abits >> (4 * i)) & 0xF);
                    pix[i] = (pix[i] & 0x00FFFFFFu) | (uint)(a4 * 255 / 15) << 24;
                }
                WriteBlock(outPix, pix, bx, by, width, height);
            }
        });
        return outPix;
    }

    public static uint[] DecodeBc3(byte[] data, int offset, int length, int width, int height)
    {
        int bw = (width + 3) / 4, bh = (height + 3) / 4;
        var outPix = new uint[width * height];
        ForEachBlockRow(bh, by =>
        {
            Span<uint> pix = stackalloc uint[16];
            Span<byte> alpha = stackalloc byte[16];
            int off = offset + by * bw * 16;
            for (int bx = 0; bx < bw; bx++, off += 16)
            {
                if (off + 16 > offset + length) return;
                var block = data.AsSpan(off, 16);
                DecodeColorBlock(block.Slice(8, 8), pix, bc1PunchThrough: false);
                DecodeSmoothAlphaBlock(block.Slice(0, 8), alpha);
                for (int i = 0; i < 16; i++)
                    pix[i] = (pix[i] & 0x00FFFFFFu) | ((uint)alpha[i] << 24);
                WriteBlock(outPix, pix, bx, by, width, height);
            }
        });
        return outPix;
    }


    private struct Bc7Mode
    {
        public int Subsets, PartitionBits, RotationBits, IndexModeBits;
        public int ColorBits, AlphaBits, EndpointPBits, SharedPBits;
        public int IndexBits, IndexBits2;

        public Bc7Mode(int ns, int pb, int rb, int isb, int cb, int ab, int epb, int spb, int ib, int ib2)
        {
            Subsets = ns; PartitionBits = pb; RotationBits = rb; IndexModeBits = isb;
            ColorBits = cb; AlphaBits = ab; EndpointPBits = epb; SharedPBits = spb;
            IndexBits = ib; IndexBits2 = ib2;
        }
    }

    private static readonly Bc7Mode[] Bc7Modes =
    {
        new(3, 4, 0, 0, 4, 0, 1, 0, 3, 0),
        new(2, 6, 0, 0, 6, 0, 0, 1, 3, 0),
        new(3, 6, 0, 0, 5, 0, 0, 0, 2, 0),
        new(2, 6, 0, 0, 7, 0, 1, 0, 2, 0),
        new(1, 0, 2, 1, 5, 6, 0, 0, 2, 3),
        new(1, 0, 2, 0, 7, 8, 0, 0, 2, 2),
        new(1, 0, 0, 0, 7, 7, 1, 0, 4, 0),
        new(2, 6, 0, 0, 5, 5, 1, 0, 2, 0),
    };

    private static readonly byte[,] Partition2 = new byte[64, 16]
    {
        {0,0,1,1, 0,0,1,1, 0,0,1,1, 0,0,1,1},
        {0,0,0,1, 0,0,0,1, 0,0,0,1, 0,0,0,1},
        {0,1,1,1, 0,1,1,1, 0,1,1,1, 0,1,1,1},
        {0,0,0,1, 0,0,1,1, 0,0,1,1, 0,1,1,1},
        {0,0,0,0, 0,0,0,1, 0,0,0,1, 0,0,1,1},
        {0,0,1,1, 0,1,1,1, 0,1,1,1, 1,1,1,1},
        {0,0,0,1, 0,0,1,1, 0,1,1,1, 1,1,1,1},
        {0,0,0,0, 0,0,0,1, 0,0,1,1, 0,1,1,1},
        {0,0,0,0, 0,0,0,0, 0,0,0,1, 0,0,1,1},
        {0,0,1,1, 0,1,1,1, 1,1,1,1, 1,1,1,1},
        {0,0,0,0, 0,0,0,1, 0,1,1,1, 1,1,1,1},
        {0,0,0,0, 0,0,0,0, 0,0,0,1, 0,1,1,1},
        {0,0,0,1, 0,1,1,1, 1,1,1,1, 1,1,1,1},
        {0,0,0,0, 0,0,0,0, 1,1,1,1, 1,1,1,1},
        {0,0,0,0, 1,1,1,1, 1,1,1,1, 1,1,1,1},
        {0,0,0,0, 0,0,0,0, 0,0,0,0, 1,1,1,1},
        {0,0,0,0, 1,0,0,0, 1,1,1,0, 1,1,1,1},
        {0,1,1,1, 0,0,0,1, 0,0,0,0, 0,0,0,0},
        {0,0,0,0, 0,0,0,0, 1,0,0,0, 1,1,1,0},
        {0,1,1,1, 0,0,1,1, 0,0,0,1, 0,0,0,0},
        {0,0,1,1, 0,0,0,1, 0,0,0,0, 0,0,0,0},
        {0,0,0,0, 1,0,0,0, 1,1,0,0, 1,1,1,0},
        {0,0,0,0, 0,0,0,0, 1,0,0,0, 1,1,0,0},
        {0,1,1,1, 0,0,1,1, 0,0,1,1, 0,0,0,1},
        {0,0,1,1, 0,0,0,1, 0,0,0,1, 0,0,0,0},
        {0,0,0,0, 1,0,0,0, 1,0,0,0, 1,1,0,0},
        {0,1,1,0, 0,1,1,0, 0,1,1,0, 0,1,1,0},
        {0,0,1,1, 0,1,1,0, 0,1,1,0, 1,1,0,0},
        {0,0,0,1, 0,1,1,1, 1,1,1,0, 1,0,0,0},
        {0,0,0,0, 1,1,1,1, 1,1,1,1, 0,0,0,0},
        {0,1,1,1, 0,0,0,1, 1,0,0,0, 1,1,1,0},
        {0,0,1,1, 1,0,0,1, 1,0,0,1, 1,1,0,0},
        {0,1,0,1, 0,1,0,1, 0,1,0,1, 0,1,0,1},
        {0,0,0,0, 1,1,1,1, 0,0,0,0, 1,1,1,1},
        {0,1,0,1, 1,0,1,0, 0,1,0,1, 1,0,1,0},
        {0,0,1,1, 0,0,1,1, 1,1,0,0, 1,1,0,0},
        {0,0,1,1, 1,1,0,0, 0,0,1,1, 1,1,0,0},
        {0,1,0,1, 0,1,0,1, 1,0,1,0, 1,0,1,0},
        {0,1,1,0, 1,0,0,1, 0,1,1,0, 1,0,0,1},
        {0,1,0,1, 1,0,1,0, 1,0,1,0, 0,1,0,1},
        {0,1,1,1, 0,0,1,1, 1,1,0,0, 1,1,1,0},
        {0,0,0,1, 0,0,1,1, 1,1,0,0, 1,0,0,0},
        {0,0,1,1, 0,0,1,0, 0,1,0,0, 1,1,0,0},
        {0,0,1,1, 1,0,1,1, 1,1,0,1, 1,1,0,0},
        {0,1,1,0, 1,0,0,1, 1,0,0,1, 0,1,1,0},
        {0,0,1,1, 1,1,0,0, 1,1,0,0, 0,0,1,1},
        {0,1,1,0, 0,1,1,0, 1,0,0,1, 1,0,0,1},
        {0,0,0,0, 0,1,1,0, 0,1,1,0, 0,0,0,0},
        {0,1,0,0, 1,1,1,0, 0,1,0,0, 0,0,0,0},
        {0,0,1,0, 0,1,1,1, 0,0,1,0, 0,0,0,0},
        {0,0,0,0, 0,0,1,0, 0,1,1,1, 0,0,1,0},
        {0,0,0,0, 0,1,0,0, 1,1,1,0, 0,1,0,0},
        {0,1,1,0, 1,1,0,0, 1,0,0,1, 0,0,1,1},
        {0,0,1,1, 0,1,1,0, 1,1,0,0, 1,0,0,1},
        {0,1,1,0, 0,0,1,1, 1,0,0,1, 1,1,0,0},
        {0,0,1,1, 1,0,0,1, 1,1,0,0, 0,1,1,0},
        {0,1,1,0, 1,1,0,0, 1,1,0,0, 1,0,0,1},
        {0,1,1,0, 0,0,1,1, 0,0,1,1, 1,0,0,1},
        {0,1,1,1, 1,1,1,0, 1,0,0,0, 0,0,0,1},
        {0,0,0,1, 1,0,0,0, 1,1,1,0, 0,1,1,1},
        {0,0,0,0, 1,1,1,1, 0,0,1,1, 0,0,1,1},
        {0,0,1,1, 0,0,1,1, 1,1,1,1, 0,0,0,0},
        {0,0,1,0, 0,0,1,0, 1,1,1,0, 1,1,1,0},
        {0,1,0,0, 0,1,0,0, 0,1,1,1, 0,1,1,1},
    };

    private static readonly byte[,] Partition3 = new byte[64, 16]
    {
        {0,0,1,1, 0,0,1,1, 0,2,2,1, 2,2,2,2},
        {0,0,0,1, 0,0,1,1, 2,2,1,1, 2,2,2,1},
        {0,0,0,0, 2,0,0,1, 2,2,1,1, 2,2,1,1},
        {0,2,2,2, 0,0,2,2, 0,0,1,1, 0,1,1,1},
        {0,0,0,0, 0,0,0,0, 1,1,2,2, 1,1,2,2},
        {0,0,1,1, 0,0,1,1, 0,0,2,2, 0,0,2,2},
        {0,0,2,2, 0,0,2,2, 1,1,1,1, 1,1,1,1},
        {0,0,1,1, 0,0,1,1, 2,2,1,1, 2,2,1,1},
        {0,0,0,0, 0,0,0,0, 1,1,1,1, 2,2,2,2},
        {0,0,0,0, 1,1,1,1, 1,1,1,1, 2,2,2,2},
        {0,0,0,0, 1,1,1,1, 2,2,2,2, 2,2,2,2},
        {0,0,1,2, 0,0,1,2, 0,0,1,2, 0,0,1,2},
        {0,1,1,2, 0,1,1,2, 0,1,1,2, 0,1,1,2},
        {0,1,2,2, 0,1,2,2, 0,1,2,2, 0,1,2,2},
        {0,0,1,1, 0,1,1,2, 1,1,2,2, 1,2,2,2},
        {0,0,1,1, 2,0,0,1, 2,2,0,0, 2,2,2,0},
        {0,0,0,1, 0,0,1,1, 0,1,1,2, 1,1,2,2},
        {0,1,1,1, 0,0,1,1, 2,0,0,1, 2,2,0,0},
        {0,0,0,0, 1,1,2,2, 1,1,2,2, 1,1,2,2},
        {0,0,2,2, 0,0,2,2, 0,0,2,2, 1,1,1,1},
        {0,1,1,1, 0,1,1,1, 0,2,2,2, 0,2,2,2},
        {0,0,0,1, 0,0,0,1, 2,2,2,1, 2,2,2,1},
        {0,0,0,0, 0,0,1,1, 0,1,2,2, 0,1,2,2},
        {0,0,0,0, 1,1,0,0, 2,2,1,0, 2,2,1,0},
        {0,1,2,2, 0,1,2,2, 0,0,1,1, 0,0,0,0},
        {0,0,1,2, 0,0,1,2, 1,1,2,2, 2,2,2,2},
        {0,1,1,0, 1,2,2,1, 1,2,2,1, 0,1,1,0},
        {0,0,0,0, 0,1,1,0, 1,2,2,1, 1,2,2,1},
        {0,0,2,2, 1,1,0,2, 1,1,0,2, 0,0,2,2},
        {0,1,1,0, 0,1,1,0, 2,0,0,2, 2,2,2,2},
        {0,0,1,1, 0,1,2,2, 0,1,2,2, 0,0,1,1},
        {0,0,0,0, 2,0,0,0, 2,2,1,1, 2,2,2,1},
        {0,0,0,0, 0,0,0,2, 1,1,2,2, 1,2,2,2},
        {0,2,2,2, 0,0,2,2, 0,0,1,2, 0,0,1,1},
        {0,0,1,1, 0,0,1,2, 0,0,2,2, 0,2,2,2},
        {0,1,2,0, 0,1,2,0, 0,1,2,0, 0,1,2,0},
        {0,0,0,0, 1,1,1,1, 2,2,2,2, 0,0,0,0},
        {0,1,2,0, 1,2,0,1, 2,0,1,2, 0,1,2,0},
        {0,1,2,0, 2,0,1,2, 1,2,0,1, 0,1,2,0},
        {0,0,1,1, 2,2,0,0, 1,1,2,2, 0,0,1,1},
        {0,0,1,1, 1,1,2,2, 2,2,0,0, 0,0,1,1},
        {0,1,0,1, 0,1,0,1, 2,2,2,2, 2,2,2,2},
        {0,0,0,0, 0,0,0,0, 2,1,2,1, 2,1,2,1},
        {0,0,2,2, 1,1,2,2, 0,0,2,2, 1,1,2,2},
        {0,0,2,2, 0,0,1,1, 0,0,2,2, 0,0,1,1},
        {0,2,2,0, 1,2,2,1, 0,2,2,0, 1,2,2,1},
        {0,1,0,1, 2,2,2,2, 2,2,2,2, 0,1,0,1},
        {0,0,0,0, 2,1,2,1, 2,1,2,1, 2,1,2,1},
        {0,1,0,1, 0,1,0,1, 0,1,0,1, 2,2,2,2},
        {0,2,2,2, 0,1,1,1, 0,2,2,2, 0,1,1,1},
        {0,0,0,2, 1,1,1,2, 0,0,0,2, 1,1,1,2},
        {0,0,0,0, 2,1,1,2, 2,1,1,2, 2,1,1,2},
        {0,2,2,2, 0,1,1,1, 0,1,1,1, 0,2,2,2},
        {0,0,0,2, 1,1,1,2, 1,1,1,2, 0,0,0,2},
        {0,1,1,0, 0,1,1,0, 0,1,1,0, 2,2,2,2},
        {0,0,0,0, 0,0,0,0, 2,1,1,2, 2,1,1,2},
        {0,1,1,0, 0,1,1,0, 2,2,2,2, 2,2,2,2},
        {0,0,2,2, 0,0,1,1, 0,0,1,1, 0,0,2,2},
        {0,0,2,2, 1,1,2,2, 1,1,2,2, 0,0,2,2},
        {0,0,0,0, 0,0,0,0, 0,0,0,0, 2,1,1,2},
        {0,0,0,2, 0,0,0,1, 0,0,0,2, 0,0,0,1},
        {0,2,2,2, 1,2,2,2, 0,2,2,2, 1,2,2,2},
        {0,1,0,1, 2,2,2,2, 2,2,2,2, 2,2,2,2},
        {0,1,1,1, 2,0,1,1, 2,2,0,1, 2,2,2,0},
    };

    private static readonly byte[] Anchor2 =
    {
        15,15,15,15,15,15,15,15,
        15,15,15,15,15,15,15,15,
        15, 2, 8, 2, 2, 8, 8,15,
         2, 8, 2, 2, 8, 8, 2, 2,
        15,15, 6, 8, 2, 8,15,15,
         2, 8, 2, 2, 2,15,15, 6,
         6, 2, 6, 8,15,15, 2, 2,
        15,15,15,15,15, 2, 2,15,
    };

    private static readonly byte[] Anchor3B =
    {
         3, 3,15,15, 8, 3,15,15,
         8, 8, 6, 6, 6, 5, 3, 3,
         3, 3, 8,15, 3, 3, 6,10,
         5, 8, 8, 6, 8, 5,15,15,
         8,15, 3, 5, 6,10, 8,15,
        15, 3,15, 5,15,15,15,15,
         3,15, 5, 5, 5, 8, 5,10,
         5,10, 8,13,15,12, 3, 3,
    };

    private static readonly byte[] Anchor3C =
    {
        15, 8, 8, 3,15,15, 3, 8,
        15,15,15,15,15,15,15, 8,
        15, 8,15, 3,15, 8,15, 8,
         3,15, 6,10,15,15,10, 8,
        15, 3,15,10,10, 8, 9,10,
         6,15, 8,15, 3, 6, 6, 8,
        15, 3,15,15,15,15,15,15,
        15,15,15,15, 3,15,15, 8,
    };

    private static readonly byte[] Weights2 = { 0, 21, 43, 64 };
    private static readonly byte[] Weights3 = { 0, 9, 18, 27, 37, 46, 55, 64 };
    private static readonly byte[] Weights4 = { 0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64 };

    private ref struct BitReader
    {
        private readonly ReadOnlySpan<byte> _data;
        private int _pos;

        public BitReader(ReadOnlySpan<byte> data) { _data = data; _pos = 0; }

        public int Read(int count)
        {
            int result = 0;
            for (int i = 0; i < count; i++)
            {
                int bit = (_data[_pos >> 3] >> (_pos & 7)) & 1;
                result |= bit << i;
                _pos++;
            }
            return result;
        }
    }

    private static int Interp(int a, int b, int weight) => (a * (64 - weight) + b * weight + 32) >> 6;

    private static void DecodeBc7Block(ReadOnlySpan<byte> block, Span<uint> pix16)
    {
        var br = new BitReader(block);

        int mode = 0;
        while (mode < 8 && br.Read(1) == 0) mode++;
        if (mode >= 8)
        {
            pix16.Clear();
            return;
        }

        var m = Bc7Modes[mode];
        int rotation = m.RotationBits > 0 ? br.Read(m.RotationBits) : 0;
        int idxMode = m.IndexModeBits > 0 ? br.Read(m.IndexModeBits) : 0;
        int partition = m.PartitionBits > 0 ? br.Read(m.PartitionBits) : 0;

        int numEndpoints = m.Subsets * 2;
        Span<int> er = stackalloc int[6];
        Span<int> eg = stackalloc int[6];
        Span<int> eb = stackalloc int[6];
        Span<int> ea = stackalloc int[6];

        for (int i = 0; i < numEndpoints; i++) er[i] = br.Read(m.ColorBits);
        for (int i = 0; i < numEndpoints; i++) eg[i] = br.Read(m.ColorBits);
        for (int i = 0; i < numEndpoints; i++) eb[i] = br.Read(m.ColorBits);
        if (m.AlphaBits > 0)
            for (int i = 0; i < numEndpoints; i++) ea[i] = br.Read(m.AlphaBits);

        Span<int> pbits = stackalloc int[6];
        bool hasP = m.EndpointPBits > 0 || m.SharedPBits > 0;
        if (m.EndpointPBits > 0)
        {
            for (int i = 0; i < numEndpoints; i++) pbits[i] = br.Read(1);
        }
        else if (m.SharedPBits > 0)
        {
            for (int s = 0; s < m.Subsets; s++)
            {
                int p = br.Read(1);
                pbits[s * 2] = p; pbits[s * 2 + 1] = p;
            }
        }

        int cprec = m.ColorBits + (hasP ? 1 : 0);
        int aprec = m.AlphaBits + (hasP ? 1 : 0);
        for (int i = 0; i < numEndpoints; i++)
        {
            int r = er[i], g = eg[i], b = eb[i], a = ea[i];
            if (hasP)
            {
                r = (r << 1) | pbits[i];
                g = (g << 1) | pbits[i];
                b = (b << 1) | pbits[i];
                if (m.AlphaBits > 0) a = (a << 1) | pbits[i];
            }
            er[i] = (r << (8 - cprec)) | (r >> (2 * cprec - 8));
            eg[i] = (g << (8 - cprec)) | (g >> (2 * cprec - 8));
            eb[i] = (b << (8 - cprec)) | (b >> (2 * cprec - 8));
            ea[i] = m.AlphaBits > 0 ? (a << (8 - aprec)) | (a >> (2 * aprec - 8)) : 255;
        }

        Span<int> subsetOf = stackalloc int[16];
        Span<bool> isAnchor = stackalloc bool[16];
        isAnchor[0] = true;
        for (int i = 0; i < 16; i++)
        {
            subsetOf[i] = m.Subsets switch
            {
                1 => 0,
                2 => Partition2[partition, i],
                _ => Partition3[partition, i],
            };
        }
        if (m.Subsets == 2)
            isAnchor[Anchor2[partition]] = true;
        else if (m.Subsets == 3)
        {
            isAnchor[Anchor3B[partition]] = true;
            isAnchor[Anchor3C[partition]] = true;
        }

        Span<int> index1 = stackalloc int[16];
        Span<int> index2 = stackalloc int[16];
        for (int i = 0; i < 16; i++)
            index1[i] = br.Read(isAnchor[i] ? m.IndexBits - 1 : m.IndexBits);
        if (m.IndexBits2 > 0)
            for (int i = 0; i < 16; i++)
                index2[i] = br.Read(i == 0 ? m.IndexBits2 - 1 : m.IndexBits2);

        byte[] WeightsFor(int bits) => bits switch { 2 => Weights2, 3 => Weights3, _ => Weights4 };
        byte[] cw = WeightsFor(m.IndexBits);
        byte[] aw = cw;
        Span<int> colorIdx = index1, alphaIdx = index1;
        if (m.IndexBits2 > 0)
        {
            if (idxMode == 1)
            {
                colorIdx = index2; cw = WeightsFor(m.IndexBits2);
                alphaIdx = index1; aw = WeightsFor(m.IndexBits);
            }
            else
            {
                colorIdx = index1; cw = WeightsFor(m.IndexBits);
                alphaIdx = index2; aw = WeightsFor(m.IndexBits2);
            }
        }

        for (int i = 0; i < 16; i++)
        {
            int s = subsetOf[i];
            int e0 = s * 2, e1 = s * 2 + 1;
            int wc = cw[colorIdx[i]];
            int wa = aw[alphaIdx[i]];
            int r = Interp(er[e0], er[e1], wc);
            int g = Interp(eg[e0], eg[e1], wc);
            int b = Interp(eb[e0], eb[e1], wc);
            int a = Interp(ea[e0], ea[e1], wa);
            switch (rotation)
            {
                case 1: (a, r) = (r, a); break;
                case 2: (a, g) = (g, a); break;
                case 3: (a, b) = (b, a); break;
            }
            pix16[i] = Pack(r, g, b, a);
        }
    }

    public static uint[] DecodeBc7(byte[] data, int offset, int length, int width, int height)
    {
        int bw = (width + 3) / 4, bh = (height + 3) / 4;
        var outPix = new uint[width * height];
        ForEachBlockRow(bh, by =>
        {
            Span<uint> pix = stackalloc uint[16];
            int off = offset + by * bw * 16;
            for (int bx = 0; bx < bw; bx++, off += 16)
            {
                if (off + 16 > offset + length) return;
                DecodeBc7Block(data.AsSpan(off, 16), pix);
                WriteBlock(outPix, pix, bx, by, width, height);
            }
        });
        return outPix;
    }
}
