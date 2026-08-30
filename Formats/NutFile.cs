using System;
using System.Buffers.Binary;

namespace NamcoLumenViewaaa.Formats;

public class NutFile
{
    public class Tex
    {
        public int GidxId = -1;
        public int Width, Height, Format, MipCount;
        public int DataOffset, DataSize;
    }

    public List<Tex> Textures = new();
    public byte[] Data;

    public static bool Identify(byte[] data)
        => data.Length >= 0x10 &&
           data[0] == (byte)'N' && data[1] == (byte)'T' && data[2] == (byte)'P' && data[3] == (byte)'3';

    public static NutFile Load(string path)
        => Parse(File.ReadAllBytes(path), Path.GetFileName(path));

    public static NutFile Parse(byte[] data, string label)
    {
        if (!Identify(data))
            throw new InvalidDataException($"{label}: NTP3 ではありません (.nut のヘッダなし)");

        var f = new NutFile { Data = data };
        int count = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(6));
        int off = 0x10;
        for (int i = 0; i < count && off + 0x18 <= data.Length; i++)
        {
            int totalSize = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(off));
            var t = new Tex
            {
                DataSize = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(off + 8)),
                MipCount = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(off + 16)),
                Format = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(off + 18)),
                Width = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(off + 20)),
                Height = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(off + 22)),
            };
            int headerSize = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(off + 12));
            t.DataOffset = off + headerSize;

            for (int p = off + 0x18; p + 12 <= off + headerSize; p += 4)
                if (data[p] == 'G' && data[p + 1] == 'I' && data[p + 2] == 'D' && data[p + 3] == 'X')
                {
                    t.GidxId = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(p + 8));
                    break;
                }
            if (t.GidxId < 0) t.GidxId = i;

            f.Textures.Add(t);
            if (totalSize <= 0) break;
            off += totalSize;
        }
        return f;
    }

    public uint[] DecodePixels(int index)
    {
        var t = Textures[index];
        int w = t.Width, h = t.Height;
        int mip0 = t.Format is 0 or 1 or 2
            ? ((w + 3) / 4) * ((h + 3) / 4) * (t.Format == 0 ? 8 : 16)
            : w * h * 4;
        int size = Math.Min(mip0, t.DataSize);

        switch (t.Format)
        {
            case 0: return BlockDecoder.DecodeBc1(Data, t.DataOffset, size, w, h);
            case 1: return BlockDecoder.DecodeBc2(Data, t.DataOffset, size, w, h);
            case 2: return BlockDecoder.DecodeBc3(Data, t.DataOffset, size, w, h);
            case 14 or 17:
            {
                var pix = new uint[w * h];
                var span = Data.AsSpan(t.DataOffset, size);
                for (int i = 0; i < pix.Length && i * 4 + 3 < span.Length; i++)
                {
                    int o = i * 4;
                    pix[i] = (uint)((span[o] << 24) | (span[o + 3] << 16) | (span[o + 2] << 8) | span[o + 1]);
                }
                return pix;
            }
            default:
                throw new NotSupportedException($"未対応の NUT フォーマット: {t.Format}");
        }
    }
}
