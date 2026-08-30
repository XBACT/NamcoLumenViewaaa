using System;
using System.Buffers.Binary;
using System.Text;

namespace NamcoLumenViewaaa.Formats;


public class NulmPlacement
{
    public int CharacterId, PlacementId, Unk1, NameId;
    public short Flags, Blend, Depth;
    public short ClipDepth, Unk5, Unk6;
    public ushort PosFlags;
    public short PosId;
    public int ColorMultId, ColorAddId;
}

public class NulmFrame
{
    public int Id;
    public List<(int unk1, short depth)> Removals = new();
    public List<NulmPlacement> Placements = new();
    public List<int> ActionIds = new();
}

public class NulmScript
{
    public bool Stop, Play;
    public List<(int LabelId, int Frame)> Gotos = new();
    public List<byte> OtherOps;

    public bool Conditional => Gotos.Count > 1;
    public bool Halts => Stop || Conditional;
    public int GotoLabelStringId => Gotos.Count > 0 ? Gotos[^1].LabelId : -1;
    public int GotoFrame => Gotos.Count > 0 ? Gotos[^1].Frame : -1;
}

public class NulmLabel
{
    public int NameId, StartFrame, KeyframeId;
}

public class NulmSprite
{
    public int CharacterId;

    public int NameId;

    public List<NulmLabel> Labels = new();
    public List<NulmFrame> Frames = new();
    public List<NulmFrame> Keyframes = new();

    public List<NulmFrame> Timeline => Frames.Count > 0 ? Frames : Keyframes;
}

public class NulmGraphic
{
    public int AtlasId;
    public short FillType;
    public float[][] Verts;
    public ushort[] Indices;
    public bool UvNormalized;
}

public class NulmShape
{
    public int CharacterId, BoundsId;
    public List<NulmGraphic> Graphics = new();
}

public class NulmText
{
    public int CharacterId;
    public int TextId;
    public int BoundsId;
    public int Align;
    public float Size;
    public float Outline;
    public int FontIndex;
    public int[] RawWords = Array.Empty<int>();

    public bool Multiline => RawWords.Length > 9 && (RawWords[9] & 1) != 0;
}

public class NulmAtlas
{
    public int Id, NameId;
    public float Width, Height;
}

public class NulmFontDef
{
    public int Id, LogicalNameId, NameId;
}

public class NulmMovie
{
    public List<string> Strings = new();
    public List<float[]> Colors = new();
    public List<float[]> Transforms = new();
    public List<float[]> Positions = new();
    public List<float[]> Bounds = new();
    public List<NulmAtlas> Atlases = new();
    public List<NulmFontDef> Fonts = new();
    public List<NulmShape> Shapes = new();
    public List<NulmSprite> Sprites = new();
    public List<int> TextCharacterIds = new();
    public List<NulmText> Texts = new();
    public List<NulmScript> Scripts = new();
    public float FrameRate = 60, Width = 1920, Height = 1080;

    public int ResolveFontLogical(int fontIndex)
    {
        foreach (var f in Fonts)
            if (f.Id == fontIndex && f.LogicalNameId >= 0 && f.LogicalNameId < Strings.Count
                && int.TryParse(Strings[f.LogicalNameId], out int lid))
                return lid;
        return -1;
    }

    private class Reader
    {
        public byte[] D;
        public int P;
        public bool BE;
        public int I32() { var s = D.AsSpan(P); int v = BE ? BinaryPrimitives.ReadInt32BigEndian(s) : BinaryPrimitives.ReadInt32LittleEndian(s); P += 4; return v; }
        public uint U32() { var s = D.AsSpan(P); uint v = BE ? BinaryPrimitives.ReadUInt32BigEndian(s) : BinaryPrimitives.ReadUInt32LittleEndian(s); P += 4; return v; }
        public short I16() { var s = D.AsSpan(P); short v = BE ? BinaryPrimitives.ReadInt16BigEndian(s) : BinaryPrimitives.ReadInt16LittleEndian(s); P += 2; return v; }
        public ushort U16() { var s = D.AsSpan(P); ushort v = BE ? BinaryPrimitives.ReadUInt16BigEndian(s) : BinaryPrimitives.ReadUInt16LittleEndian(s); P += 2; return v; }
        public float F32() { var s = D.AsSpan(P); float v = BE ? BinaryPrimitives.ReadSingleBigEndian(s) : BinaryPrimitives.ReadSingleLittleEndian(s); P += 4; return v; }
        public void Skip(int n) => P += n;
    }

    private const uint TagSymbols = 0xF001, TagColors = 0xF002, TagTransforms = 0xF003,
        TagBounds = 0xF004, TagActionScript = 0xF005, TagAtlases = 0xF007, TagProperties = 0xF00C,
        TagShape = 0xF022, TagPositions = 0xF103, TagFontTable = 0x000A, TagDynamicText = 0x0025,
        TagDefineSprite = 0x0027, TagKeyframe = 0xF105,
        TagPlaceObject = 0x0004, TagRemoveObject = 0x0005, TagDoAction = 0x000C,
        TagEnd = 0xFF00;

    public static NulmMovie Parse(string path) => Parse(File.ReadAllBytes(path));

    private static readonly Encoding Utf8Strict = new UTF8Encoding(false, true);
    private static readonly Encoding ShiftJis = GetShiftJis();

    private static Encoding GetShiftJis()
    {
        try
        {
            Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(932);
        }
        catch { return null; }
    }

    private static string DecodeString(byte[] data, int off, int len)
    {
        try { return Utf8Strict.GetString(data, off, len); }
        catch (DecoderFallbackException)
        {
            return ShiftJis != null ? ShiftJis.GetString(data, off, len)
                                    : Encoding.UTF8.GetString(data, off, len);
        }
    }

    public static NulmMovie Parse(byte[] data)
    {
        if (data.Length < 0x48 || data[0] != 'L' || data[1] != 'M' || data[2] != 'B' || data[3] != 0)
            throw new InvalidDataException("LMB マジックがありません (.nulm ではない)");

        bool be = data[0x40] == 0 && data[0x41] == 0;

        var r = new Reader { D = data, P = 0x40, BE = be };
        var lm = new NulmMovie();

        while (r.P + 8 <= data.Length)
        {
            uint tag = r.U32();
            uint size = r.U32();
            int end = r.P + (int)size * 4;

            if (tag == TagEnd) break;

            switch (tag)
            {
                case TagSymbols:
                {
                    int n = r.I32();
                    while (lm.Strings.Count < n)
                    {
                        int len = r.I32();
                        lm.Strings.Add(DecodeString(data, r.P, len));
                        r.Skip(len);
                        r.Skip(4 - (r.P % 4));
                    }
                    r.P = end;
                    break;
                }
                case TagColors:
                {
                    int n = r.I32();
                    for (int i = 0; i < n; i++)
                        lm.Colors.Add(new[] { r.I16() / 256f, r.I16() / 256f, r.I16() / 256f, r.I16() / 256f });
                    r.P = end;
                    break;
                }
                case TagTransforms:
                {
                    int n = r.I32();
                    for (int i = 0; i < n; i++)
                        lm.Transforms.Add(new[] { r.F32(), r.F32(), r.F32(), r.F32(), r.F32(), r.F32() });
                    r.P = end;
                    break;
                }
                case TagPositions:
                {
                    int n = r.I32();
                    for (int i = 0; i < n; i++)
                        lm.Positions.Add(new[] { r.F32(), r.F32() });
                    r.P = end;
                    break;
                }
                case TagBounds:
                {
                    int n = r.I32();
                    for (int i = 0; i < n; i++)
                        lm.Bounds.Add(new[] { r.F32(), r.F32(), r.F32(), r.F32() });
                    r.P = end;
                    break;
                }
                case TagProperties:
                {
                    r.Skip(4 * 6);
                    r.U16(); r.U16();
                    lm.FrameRate = r.F32();
                    lm.Width = r.F32();
                    lm.Height = r.F32();
                    r.P = end;
                    break;
                }
                case TagAtlases:
                {
                    int n = r.I32();
                    for (int i = 0; i < n; i++)
                        lm.Atlases.Add(new NulmAtlas { Id = r.I32(), NameId = r.I32(), Width = r.F32(), Height = r.F32() });
                    r.P = end;
                    break;
                }
                case TagShape when size == 4:
                {
                    var sh = new NulmShape { CharacterId = r.I32() };
                    r.I32();
                    sh.BoundsId = r.I32();
                    int ng = r.I32();
                    for (int gi = 0; gi < ng; gi++)
                    {
                        r.U32();
                        uint gsz = r.U32();
                        int nv = Math.Max(0, ((int)gsz - 2) / 4);
                        var g = new NulmGraphic { FillType = 0 };
                        g.Verts = new float[nv][];
                        for (int vi = 0; vi < nv; vi++)
                            g.Verts[vi] = new[] { r.F32(), r.F32(), r.F32(), r.F32() };
                        g.AtlasId = r.I32();
                        r.U32();
                        var idx = new List<ushort>();
                        for (int t = 2; t < nv; t++)
                        {
                            idx.Add(0);
                            idx.Add((ushort)(t - 1));
                            idx.Add((ushort)t);
                        }
                        g.Indices = idx.ToArray();
                        float mu = 0;
                        float uMin = float.MaxValue, uMax = float.MinValue, vMin = float.MaxValue, vMax = float.MinValue;
                        float xMin = float.MaxValue, xMax = float.MinValue, yMin = float.MaxValue, yMax = float.MinValue;
                        foreach (var v in g.Verts)
                        {
                            mu = Math.Max(mu, Math.Abs(v[2]));
                            mu = Math.Max(mu, Math.Abs(v[3]));
                            xMin = Math.Min(xMin, v[0]); xMax = Math.Max(xMax, v[0]);
                            yMin = Math.Min(yMin, v[1]); yMax = Math.Max(yMax, v[1]);
                            uMin = Math.Min(uMin, v[2]); uMax = Math.Max(uMax, v[2]);
                            vMin = Math.Min(vMin, v[3]); vMax = Math.Max(vMax, v[3]);
                        }
                        g.UvNormalized = g.Verts.Length == 0 || mu <= 1.5f;
                        var atl = lm.Atlases.FirstOrDefault(a => a.Id == g.AtlasId);
                        if (g.Verts.Length > 0 && atl != null && atl.Width > 1 && atl.Height > 1)
                        {
                            double texel = 0, norm = 0;
                            int axes = 0;
                            void Score(float span, float uvSpan, float dim)
                            {
                                if (span < 0.001f || uvSpan < 0.0001f) return;
                                texel += Math.Abs(Math.Log(span / uvSpan));
                                norm += Math.Abs(Math.Log(span / (uvSpan * dim)));
                                axes++;
                            }
                            Score(xMax - xMin, uMax - uMin, atl.Width);
                            Score(yMax - yMin, vMax - vMin, atl.Height);
                            if (axes > 0) g.UvNormalized = norm <= texel;
                        }
                        sh.Graphics.Add(g);
                    }
                    lm.Shapes.Add(sh);
                    break;
                }
                case TagShape:
                {
                    var sh = new NulmShape { CharacterId = r.I32() };
                    r.I32();
                    sh.BoundsId = r.I32();
                    r.I32();
                    int ng = r.I32();
                    for (int gi = 0; gi < ng; gi++)
                    {
                        r.U32(); r.U32();
                        var g = new NulmGraphic { AtlasId = r.I32(), FillType = r.I16() };
                        int nv = r.I16();
                        int ni = r.I32();
                        g.Verts = new float[nv][];
                        for (int vi = 0; vi < nv; vi++)
                            g.Verts[vi] = new[] { r.F32(), r.F32(), r.F32(), r.F32() };
                        g.Indices = new ushort[ni];
                        for (int ii = 0; ii < ni; ii++)
                            g.Indices[ii] = r.U16();
                        if (ni % 2 != 0) r.Skip(2);
                        float maxUv = 0;
                        foreach (var v in g.Verts)
                        {
                            maxUv = Math.Max(maxUv, Math.Abs(v[2]));
                            maxUv = Math.Max(maxUv, Math.Abs(v[3]));
                        }
                        g.UvNormalized = g.Verts.Length == 0 || maxUv <= 1.5f;
                        sh.Graphics.Add(g);
                    }
                    lm.Shapes.Add(sh);
                    break;
                }
                case TagFontTable:
                {
                    int n = r.I32();
                    for (int i = 0; i < n && r.P + 20 <= end; i++)
                    {
                        var fd = new NulmFontDef { Id = r.I32(), LogicalNameId = r.I32(), NameId = r.I32() };
                        r.I32(); r.I32();
                        lm.Fonts.Add(fd);
                    }
                    r.P = end;
                    break;
                }
                case TagDynamicText:
                {
                    int nWords = Math.Min(16, Math.Max(0, (end - r.P) / 4));
                    var words = new int[nWords];
                    for (int wi = 0; wi < nWords; wi++) words[wi] = r.I32();
                    int W(int i) => i < nWords ? words[i] : 0;
                    var tx = new NulmText
                    {
                        RawWords = words,
                        CharacterId = W(0),
                        TextId = W(2),
                        FontIndex = W(3),
                        BoundsId = W(5),
                        Align = W(8) & 0xFFFF,
                        Size = BitConverter.Int32BitsToSingle(W(11)),
                        Outline = BitConverter.Int32BitsToSingle(W(15)),
                    };
                    lm.Texts.Add(tx);
                    lm.TextCharacterIds.Add(tx.CharacterId);
                    r.P = end;
                    break;
                }
                case TagActionScript:
                {
                    int n = r.I32();
                    for (int si = 0; si < n && r.P < end; si++)
                    {
                        int len = r.I32();
                        var sc = new NulmScript();
                        int q = r.P, lim = Math.Min(r.P + len, end);
                        while (q < lim)
                        {
                            byte op = data[q++];
                            if (op == 0) break;
                            int plen = 0;
                            if (op >= 0x80)
                            {
                                if (q + 2 > lim) break;
                                plen = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(q));
                                q += 2;
                            }
                            switch (op)
                            {
                                case 0x07: sc.Stop = true; break;
                                case 0x06: sc.Play = true; break;
                                case 0x8C:
                                    if (plen >= 2 && q + 2 <= end)
                                        sc.Gotos.Add((BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(q)), -1));
                                    break;
                                case 0x81:
                                    if (plen >= 2 && q + 2 <= end)
                                        sc.Gotos.Add((-1, BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(q))));
                                    break;
                                default:
                                    (sc.OtherOps ??= new List<byte>()).Add(op);
                                    break;
                            }
                            q += plen;
                        }
                        lm.Scripts.Add(sc);
                        r.Skip((len + 3) & ~3);
                    }
                    r.P = end;
                    break;
                }
                case TagDefineSprite:
                {
                    var sp = new NulmSprite { CharacterId = r.I32() };
                    r.I32();
                    sp.NameId = r.I32();
                    int nLabels = r.I32(), nFrames = r.I32(), nKey = r.I32();
                    r.I32();
                    for (int i = 0; i < nLabels; i++)
                    {
                        r.Skip(8);
                        sp.Labels.Add(new NulmLabel { NameId = r.I32(), StartFrame = r.I32(), KeyframeId = i });
                        r.I32();
                    }
                    for (int i = 0; i < nFrames + nKey; i++)
                    {
                        uint ft = r.U32();
                        r.U32();
                        var fr = ParseFrame(r);
                        (ft == TagKeyframe ? sp.Keyframes : sp.Frames).Add(fr);
                    }
                    lm.Sprites.Add(sp);
                    break;
                }
                default:
                    r.P = end;
                    break;
            }

            if (r.P != end && tag != TagShape && tag != TagDefineSprite)
                r.P = end;
        }

        return lm;
    }

    private static NulmFrame ParseFrame(Reader r)
    {
        var fr = new NulmFrame { Id = r.I32() };
        int n = r.I32();
        for (int i = 0; i < n; i++)
        {
            uint ct = r.U32();
            uint csz = r.U32();
            if (ct == TagRemoveObject)
            {
                int unk1 = r.I32();
                short depth = r.I16();
                r.I16();
                fr.Removals.Add((unk1, depth));
            }
            else if (ct == TagDoAction)
            {
                fr.ActionIds.Add(r.I32());
                r.I32();
            }
            else if (ct == TagPlaceObject)
            {
                fr.Placements.Add(ParsePlacement(r));
            }
            else
            {
                r.Skip((int)csz * 4);
            }
        }
        return fr;
    }

    private static NulmPlacement ParsePlacement(Reader r)
    {
        var p = new NulmPlacement
        {
            CharacterId = r.I32(),
            PlacementId = r.I32(),
            Unk1 = r.I32(),
            NameId = r.I32(),
            Flags = r.I16(),
            Blend = r.I16(),
            Depth = r.I16(),
        };
        p.ClipDepth = r.I16(); p.Unk5 = r.I16(); p.Unk6 = r.I16();
        uint posRef = r.U32();
        p.PosFlags = (ushort)(posRef & 0xFFFF);
        p.PosId = (short)(posRef >> 16);
        p.ColorMultId = r.I32();
        p.ColorAddId = r.I32();
        bool hasCm = r.I32() == 1;
        bool hasF014 = r.I32() == 1;
        if (hasCm)
        {
            r.U32();
            uint sz = r.U32();
            r.Skip((int)sz * 4);
        }
        if (hasF014)
        {
            r.U32();
            uint sz = r.U32();
            r.Skip((int)sz * 4);
        }
        return p;
    }
}
