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

    public uint[] DecodeLayerPixels(int index, int layerSize = 0)
    {
        if (layerSize <= 0) layerSize = ImageSize / ArrayCount;
        int offset = index * layerSize;
        var span = Data.AsSpan(offset, layerSize);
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
