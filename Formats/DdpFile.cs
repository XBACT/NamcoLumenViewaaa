using System;
using System.Buffers.Binary;

namespace NamcoLumenViewaaa.Formats;

public class DdpFile
{
    public class Entry
    {
        public string Name;
        public byte[] Lm;
        public List<byte[]> Nuts = new();
    }

    public List<Entry> Entries = new();

    private static readonly byte[] LmMagic = { (byte)'L', (byte)'M', (byte)'B', 0, 0, 0, 0, 0x10 };
    private static readonly byte[] NutMagic = { (byte)'N', (byte)'T', (byte)'P', (byte)'3' };

    public static bool Identify(byte[] data)
        => data.Length >= 16 && System.Text.Encoding.ASCII.GetString(data, 0, 12) == "LM_NUT_TYPE1";

    private static string _cachePath;
    private static DateTime _cacheTime;
    private static DdpFile _cacheFile;

    public static DdpFile Load(string path)
    {
        string full = Path.GetFullPath(path);
        var mtime = File.GetLastWriteTimeUtc(full);
        if (_cacheFile != null && mtime == _cacheTime &&
            string.Equals(_cachePath, full, StringComparison.OrdinalIgnoreCase))
            return _cacheFile;
        var f = Parse(File.ReadAllBytes(full), full);
        _cachePath = full;
        _cacheTime = mtime;
        _cacheFile = f;
        return f;
    }

    public static List<string> PeekEntryNames(string path)
    {
        try { return ReadPacklist(path); }
        catch { return null; }
    }

    private static List<string> ReadPacklist(string path)
    {
        string pl = Path.Combine(Path.GetDirectoryName(path) ?? ".", "packlist.txt");
        if (!File.Exists(pl)) return null;
        var names = new List<string>();
        foreach (var line in File.ReadLines(pl).Skip(1))
        {
            if (line.Length == 0) continue;
            if (line[0] != '\t' && line[0] != ' ' && line.TrimEnd().EndsWith(".lm", StringComparison.OrdinalIgnoreCase))
                names.Add(line.Trim());
        }
        return names.Count > 0 ? names : null;
    }

    private static int IndexOf(byte[] data, byte[] needle, int start)
    {
        int i = data.AsSpan(Math.Min(start, data.Length)).IndexOf(needle);
        return i < 0 ? -1 : start + i;
    }

    private static int NutSpan(byte[] data, int off)
    {
        int count = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(off + 6));
        int p = off + 16;
        for (int i = 0; i < count; i++)
        {
            if (p + 4 > data.Length) throw new InvalidDataException(".ddp 内の .nut が壊れています");
            int total = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(p));
            if (total <= 0) throw new InvalidDataException(".ddp 内の .nut が壊れています");
            p += total;
        }
        if (p > data.Length) throw new InvalidDataException(".ddp 内の .nut が壊れています");
        return p - off;
    }

    private static DdpFile Parse(byte[] data, string path)
    {
        if (!Identify(data))
            throw new InvalidDataException($"{Path.GetFileName(path)}: LM_NUT_TYPE1 ではありません (.ddp のヘッダなし)");

        int firstNut = IndexOf(data, NutMagic, 0);
        var lmOffs = new List<int>();
        for (int i = IndexOf(data, LmMagic, 0); i >= 0; i = IndexOf(data, LmMagic, i + 1))
        {
            if (firstNut >= 0 && i >= firstNut) break;
            lmOffs.Add(i);
        }
        if (lmOffs.Count == 0)
            throw new InvalidDataException($"{Path.GetFileName(path)}: .ddp 内に LMB が見つかりません");

        var nuts = new List<byte[]>();
        for (int off = firstNut; off >= 0 && off + 16 <= data.Length && data.AsSpan(off, 4).SequenceEqual(NutMagic);)
        {
            int size = NutSpan(data, off);
            nuts.Add(data[off..(off + size)]);
            off += size;
        }

        var names = ReadPacklist(path);
        var f = new DdpFile();
        for (int i = 0; i < lmOffs.Count; i++)
        {
            int end = i + 1 < lmOffs.Count ? lmOffs[i + 1] : (firstNut >= 0 ? firstNut : data.Length);
            f.Entries.Add(new Entry
            {
                Name = names != null && i < names.Count ? names[i] : $"#{i}",
                Lm = data[lmOffs[i]..end],
            });
        }

        int next = 0;
        foreach (var e in f.Entries)
        {
            int want;
            try { want = NulmMovie.Parse(e.Lm).Atlases.Count; }
            catch { want = 0; }
            for (int k = 0; k < want && next < nuts.Count; k++)
                e.Nuts.Add(nuts[next++]);
        }
        if (f.Entries.Count == 1)
            while (next < nuts.Count)
                f.Entries[0].Nuts.Add(nuts[next++]);
        return f;
    }
}
