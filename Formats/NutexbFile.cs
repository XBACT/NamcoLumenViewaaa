using System;
using System.Buffers.Binary;
using System.Drawing;
using System.Text;

namespace NamcoLumenViewaaa.Formats;

public class NutexbFile
{
    public string Name;
    public int Width, Height, Depth, MipCount, Alignment, ArrayCount, ImageSize;
    public int Format;
    public bool Ps4;
    public byte[] Data;

    public string FormatName => Format switch
    {
        0x0400 => "R8G8B8A8_UNORM",
        0x0405 => "R8G8B8A8_SRGB",
        0x0450 => "B8G8R8A8_UNORM",
        0x0455 => "B8G8R8A8_SRGB",
        0x0480 => "BC1_UNORM",
        0x0485 => "BC1_SRGB",
        0x0490 => "BC2_UNORM",
        0x0495 => "BC2_SRGB",
        0x04A0 => "BC3_UNORM",
        0x04A5 => "BC3_SRGB",
        0x04E0 => "BC7_UNORM",
        0x04E5 => "BC7_SRGB",
        _ => $"不明(0x{Format:X4})",
    };

    public static bool Identify(byte[] data)
        => data.Length >= 0xB0 &&
           data[^8] == (byte)' ' && data[^7] == (byte)'X' && data[^6] == (byte)'E' && data[^5] == (byte)'T';

    public static NutexbFile Load(string path)
    {
        byte[] data = File.ReadAllBytes(path);
        if (!Identify(data))
            throw new InvalidDataException($"{Path.GetFileName(path)}: nutexb ではありません (' XET' フッターなし)");

        var f = new NutexbFile { Data = data };
        int p = data.Length - 0x2C;
        f.Width = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(p));
        f.Height = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(p + 4));
        f.Depth = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(p + 8));
        f.Format = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(p + 12));
        f.MipCount = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(p + 20));
        f.Alignment = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(p + 24));
        f.ArrayCount = Math.Max(1, BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(p + 28)));
        f.ImageSize = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(p + 32));

        int namePos = data.Length - 0x70;
        f.Ps4 = namePos >= 0 && data[namePos] == (byte)'4' && data[namePos + 1] == (byte)'S'
                && data[namePos + 2] == (byte)'P' && data[namePos + 3] == (byte)'T';
        if (namePos >= 0 && data[namePos + 1] == (byte)'X' && data[namePos + 2] == (byte)'N' && data[namePos + 3] == (byte)'T')
        {
            int s = namePos + 4, e = s;
            while (e < data.Length && data[e] != 0 && e < s + 0x3C) e++;
            f.Name = Encoding.UTF8.GetString(data, s, e - s);
        }
        f.Name ??= Path.GetFileNameWithoutExtension(path);
        return f;
    }

    public Bitmap DecodeLayer(int index)
    {
        int layerSize = ImageSize / ArrayCount;
        var pix = DecodeLayerPixels(index, layerSize);
        return BitmapUtil.FromArgb(pix, Width, Height);
    }

    private static byte[] Ps4Unswizzle(ReadOnlySpan<byte> src, int wb, int hb, int bs)
    {
        var dst = new byte[wb * hb * bs];
        int tw = (wb + 7) / 8, th = (hb + 7) / 8;
        int idx = 0;
        for (int ty = 0; ty < th; ty++)
            for (int tx = 0; tx < tw; tx++)
                for (int t = 0; t < 64; t++, idx++)
                {
                    int mx = (t & 1) | ((t >> 1) & 2) | ((t >> 2) & 4);
                    int my = ((t >> 1) & 1) | ((t >> 2) & 2) | ((t >> 3) & 4);
                    int ox = tx * 8 + mx, oy = ty * 8 + my;
                    if (ox >= wb || oy >= hb) continue;
                    int so = idx * bs;
                    if (so + bs > src.Length) continue;
                    src.Slice(so, bs).CopyTo(dst.AsSpan((oy * wb + ox) * bs));
                }
        return dst;
    }

    public uint[] DecodeLayerPixels(int index, int layerSize = 0)
    {
        if (layerSize <= 0) layerSize = ImageSize / ArrayCount;
        int offset = index * layerSize;
        var span = Data.AsSpan(offset, layerSize);

        if (Ps4 && Format is 0x0480 or 0x0485 or 0x0490 or 0x0495 or 0x04A0 or 0x04A5 or 0x04E0 or 0x04E5)
        {
            int bs = Format is 0x0480 or 0x0485 ? 8 : 16;
            byte[] lin = Ps4Unswizzle(span, (Width + 3) / 4, (Height + 3) / 4, bs);
            return Format switch
            {
                0x0480 or 0x0485 => BlockDecoder.DecodeBc1(lin, 0, lin.Length, Width, Height),
                0x0490 or 0x0495 => BlockDecoder.DecodeBc2(lin, 0, lin.Length, Width, Height),
                0x04A0 or 0x04A5 => BlockDecoder.DecodeBc3(lin, 0, lin.Length, Width, Height),
                _ => BlockDecoder.DecodeBc7(lin, 0, lin.Length, Width, Height),
            };
        }
        if (Ps4 && Format is 0x0400 or 0x0405 or 0x0450 or 0x0455)
            span = Ps4Unswizzle(span, Width, Height, 4);

        switch (Format)
        {
            case 0x0480 or 0x0485:
                return BlockDecoder.DecodeBc1(Data, offset, layerSize, Width, Height);
            case 0x0490 or 0x0495:
                return BlockDecoder.DecodeBc2(Data, offset, layerSize, Width, Height);
            case 0x04A0 or 0x04A5:
                return BlockDecoder.DecodeBc3(Data, offset, layerSize, Width, Height);
            case 0x04E0 or 0x04E5:
                return BlockDecoder.DecodeBc7(Data, offset, layerSize, Width, Height);
            case 0x0400 or 0x0405:
            {
                var pix = new uint[Width * Height];
                for (int i = 0; i < pix.Length && i * 4 + 3 < span.Length; i++)
                {
                    int o = i * 4;
                    pix[i] = (uint)((span[o + 3] << 24) | (span[o] << 16) | (span[o + 1] << 8) | span[o + 2]);
                }
                return pix;
            }
            case 0x0450 or 0x0455:
            {
                var pix = new uint[Width * Height];
                for (int i = 0; i < pix.Length && i * 4 + 3 < span.Length; i++)
                {
                    int o = i * 4;
                    pix[i] = (uint)((span[o + 3] << 24) | (span[o + 2] << 16) | (span[o + 1] << 8) | span[o]);
                }
                return pix;
            }
            default:
                throw new NotSupportedException($"未対応の nutexb フォーマット: 0x{Format:X4}");
        }
    }
}
