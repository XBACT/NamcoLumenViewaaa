using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace NamcoLumenViewaaa.Formats;

public class AtlasImage
{
    public uint[] Pixels;
    public int Width, Height;

    public AtlasSource Source = AtlasSource.File;

    public int Layer = -1;

    public string SourceShort => Source switch
    {
        AtlasSource.File => "素材",
        AtlasSource.Text => "文字",
        AtlasSource.SolidColor => "単色",
        _ => "差し込み枠",
    };

    public string SourceLabel => Source switch
    {
        AtlasSource.File => Layer >= 0 ? $"素材 (.nutexb レイヤー {Layer})" : "素材 (.nutexb)",
        AtlasSource.Text => "文字 — このソフトが描いたもの",
        AtlasSource.SolidColor => "単色 — このソフトがカラーテーブルから作ったもの",
        _ => "差し込み枠 — このソフトが作ったプレースホルダ",
    };
}

public enum AtlasSource
{
    File,
    Text,
    SolidColor,
    Placeholder,
}

public class NulmPlayback : IDisposable
{
    public NulmMovie Movie;
    public List<AtlasImage> Atlases = new();
    public string Error;

    private readonly Dictionary<int, (char kind, object obj)> _chars = new();
    private NulmSprite _rootSprite;
    private Instance _root;

    public int GlobalFrame { get; private set; }

    public bool IgnoreStops;

    public readonly Dictionary<NulmSprite, int> Pinned = new();

    public void ClearPins() => Pinned.Clear();

    public readonly HashSet<NulmSprite> IgnoreStopSprites = new();

    public NulmSprite RootSprite => _rootSprite;

    public IEnumerable<NulmSprite> SpritesWithStops() =>
        Movie.Sprites.Where(sp => sp.Timeline.Any(fr => fr.ActionIds.Any(
            id => id >= 0 && id < Movie.Scripts.Count && Movie.Scripts[id].Halts)));

    public readonly HashSet<NulmFrame> SkippedStops = new();

    private readonly HashSet<NulmSprite> _stateTables = new();

    public IEnumerable<NulmSprite> StateTableSprites => _stateTables;

    private void FindStateTables()
    {
        const int maxGapFrames = 30;
        foreach (var sp in Movie.Sprites)
        {
            var tl = sp.Timeline;
            if (tl.Count == 0 || sp.Labels.Count < 3) continue;

            bool hasAction = tl.Any(fr => fr.ActionIds.Any(id =>
                id >= 0 && id < Movie.Scripts.Count &&
                (Movie.Scripts[id].Stop || Movie.Scripts[id].Gotos.Count > 0)));
            if (hasAction) continue;

            var starts = sp.Labels.Select(l => l.StartFrame).Distinct().OrderBy(v => v).ToList();
            if (starts[0] != 0) continue;
            int gap = tl.Count - starts[^1];
            for (int i = 1; i < starts.Count; i++) gap = Math.Max(gap, starts[i] - starts[i - 1]);
            if (gap > maxGapFrames) continue;

            _stateTables.Add(sp);
        }
    }

    private bool HoldsState(NulmSprite sp) => _stateTables.Contains(sp) || Pinned.ContainsKey(sp);

    private static int StateStartAt(NulmSprite sp, int frame)
    {
        int best = 0;
        foreach (var l in sp.Labels)
            if (l.StartFrame <= frame && l.StartFrame > best) best = l.StartFrame;
        return best;
    }

    private static int StateEndAt(NulmSprite sp, int start, int count)
    {
        int best = count;
        foreach (var l in sp.Labels)
            if (l.StartFrame > start && l.StartFrame < best) best = l.StartFrame;
        return best;
    }

    public string StateNameAt(NulmSprite sp, int frame)
    {
        NulmLabel best = null;
        foreach (var l in sp.Labels)
            if (l.StartFrame <= frame && (best == null || l.StartFrame > best.StartFrame))
                best = l;
        return best != null ? LabelName(best) : null;
    }

    public List<(NulmSprite sprite, int frame)> CurrentlyStopped()
    {
        var result = new List<(NulmSprite, int)>();
        var seen = new HashSet<(NulmSprite, int)>();
        void Visit(Instance inst)
        {
            if (inst.Stopped && seen.Add((inst.Sprite, inst.Frame)))
                result.Add((inst.Sprite, inst.Frame));
            foreach (var d in inst.Display.Values)
                if (d.Child != null) Visit(d.Child);
        }
        Visit(_root);
        return result;
    }

    public void SkipCurrentStop(NulmSprite sprite, int frame)
    {
        var tl = sprite.Timeline;
        if (frame >= 0 && frame < tl.Count)
            SkippedStops.Add(tl[frame]);
        void Visit(Instance inst)
        {
            if (inst.Sprite == sprite && inst.Frame == frame)
                inst.Stopped = false;
            foreach (var d in inst.Display.Values)
                if (d.Child != null) Visit(d.Child);
        }
        Visit(_root);
    }

    public IEnumerable<(int index, NulmFrame frame, string label)> StopFrames(NulmSprite sp)
    {
        var tl = sp.Timeline;
        for (int i = 0; i < tl.Count; i++)
        {
            bool hasStop = tl[i].ActionIds.Any(
                id => id >= 0 && id < Movie.Scripts.Count && Movie.Scripts[id].Halts);
            if (!hasStop) continue;
            var lbl = sp.Labels.FirstOrDefault(l => l.StartFrame == i);
            yield return (i, tl[i], lbl != null ? LabelName(lbl) : null);
        }
    }

    public int EffectiveFrameCount { get; private set; }

    public class DisplayItem
    {
        public int CharacterId;
        public float[] Xf = { 1, 0, 0, 1, 0, 0 };
        public int Mult = -1, Add = -1;
        public short Blend;
        public short ClipDepth;
        public Instance Child;
        public bool JustPlaced;
        public string Name;
        public bool Visible = true;
        public NulmPlayback External;

        public NulmShape TextShape;
        public string TextValue;
        public int TextAtlasId = -1;

        public bool Dead;
    }

    public class Instance
    {
        public NulmSprite Sprite;
        public int Frame;
        public bool Stopped;
        public SortedDictionary<short, DisplayItem> Display = new();
    }

    public NulmPlayback(string nulmPath, bool measureView = true)
    {
        int sep = nulmPath.IndexOf("::", StringComparison.Ordinal);
        if (sep >= 0 || nulmPath.EndsWith(".ddp", StringComparison.OrdinalIgnoreCase))
        {
            var ddp = DdpFile.Load(sep >= 0 ? nulmPath[..sep] : nulmPath);
            string entryName = sep >= 0 ? nulmPath[(sep + 2)..] : null;
            var entry = entryName == null
                ? ddp.Entries[0]
                : ddp.Entries.FirstOrDefault(e => e.Name == entryName)
                  ?? throw new InvalidDataException($".ddp 内に {entryName} が見つかりません");
            Movie = NulmMovie.Parse(entry.Lm);
            LoadAtlasesFromNuts(entry.Nuts);
        }
        else
        {
            Movie = NulmMovie.Parse(nulmPath);
            LoadAtlases(nulmPath);
        }

        foreach (var sh in Movie.Shapes) _chars[sh.CharacterId] = ('s', sh);
        foreach (var sp in Movie.Sprites) _chars[sp.CharacterId] = ('p', sp);
        BuildTextShapes();
        ConvertSolidFills();
        ReplaceRuntimeSlots();

        var placed = new HashSet<int>();
        foreach (var sp in Movie.Sprites)
            foreach (var fr in sp.Frames.Concat(sp.Keyframes))
                foreach (var p in fr.Placements)
                    placed.Add(p.CharacterId);
        var roots = Movie.Sprites.Where(sp => !placed.Contains(sp.CharacterId)).ToList();
        _rootSprite = roots.Count > 0 ? roots[^1] : Movie.Sprites.Count > 0 ? Movie.Sprites[^1] : null;
        if (_rootSprite == null)
            throw new InvalidDataException("スプライトがありません");

        EffectiveFrameCount = Math.Max(1, Movie.Sprites.Max(sp => sp.Timeline.Count));
        FindStateTables();

        _root = new Instance { Sprite = _rootSprite };
        Seek(0);
        if (measureView)
            MeasureViewRect();
        else
            ViewRect = new RectangleF(0, 0, Math.Max(1f, Movie.Width), Math.Max(1f, Movie.Height));
    }

    public RectangleF ViewRect { get; private set; }

    private void MeasureViewRect()
    {
        float stageW = Math.Max(1f, Movie.Width), stageH = Math.Max(1f, Movie.Height);
        ViewRect = new RectangleF(0, 0, stageW, stageH);
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        int frames = Math.Min(EffectiveFrameCount, 1800);
        for (int i = 0; ; i++)
        {
            BoundsInstance(_root, IdentityMat, 1f, ref minX, ref minY, ref maxX, ref maxY);
            if (i >= frames - 1) break;
            _root.Stopped = false;
            Step();
        }
        Seek(0);
        if (minX > maxX) return;
        var b = RectangleF.FromLTRB(minX - 4, minY - 4, maxX + 4, maxY + 4);
        if (b.Left >= -8 && b.Top >= -8 && b.Right <= stageW + 8 && b.Bottom <= stageH + 8) return;
        var limit = RectangleF.FromLTRB(-stageW, -stageH, stageW * 2, stageH * 2);
        b.Intersect(limit);
        ViewRect = RectangleF.Union(ViewRect, b);
    }

    private static readonly float[] IdentityMat = { 1, 0, 0, 1, 0, 0 };
    private readonly Dictionary<NulmShape, float[]> _shapeBounds = new();

    private float[] ShapeLocalBounds(NulmShape sh)
    {
        if (_shapeBounds.TryGetValue(sh, out var b)) return b;
        float nx = float.MaxValue, ny = float.MaxValue, xx = float.MinValue, xy = float.MinValue;
        foreach (var gr in sh.Graphics)
            foreach (var v in gr.Verts)
            {
                if (v[0] < nx) nx = v[0];
                if (v[0] > xx) xx = v[0];
                if (v[1] < ny) ny = v[1];
                if (v[1] > xy) xy = v[1];
            }
        b = nx > xx ? null : new[] { nx, ny, xx, xy };
        _shapeBounds[sh] = b;
        return b;
    }

    private void BoundsInstance(Instance inst, float[] parent, float alpha,
                                ref float minX, ref float minY, ref float maxX, ref float maxY)
    {
        foreach (var d in inst.Display.Values)
        {
            if (!_chars.TryGetValue(d.CharacterId, out var c)) continue;
            var mult = ColorOf(d.Mult, White);
            float a = alpha * Math.Clamp(mult[3], 0f, 1f);
            if (a <= 0.001f) continue;
            var m = MatMul(parent, d.Xf);
            if (c.kind == 's')
            {
                var b = ShapeLocalBounds((NulmShape)c.obj);
                if (b == null) continue;
                for (int i = 0; i < 4; i++)
                {
                    float x = (i & 1) == 0 ? b[0] : b[2];
                    float y = (i & 2) == 0 ? b[1] : b[3];
                    float tx = m[0] * x + m[2] * y + m[4];
                    float ty = m[1] * x + m[3] * y + m[5];
                    if (tx < minX) minX = tx;
                    if (tx > maxX) maxX = tx;
                    if (ty < minY) minY = ty;
                    if (ty > maxY) maxY = ty;
                }
            }
            else if (d.Child != null)
                BoundsInstance(d.Child, m, a, ref minX, ref minY, ref maxX, ref maxY);
        }
    }

    public HashSet<(int parent, short depth, int child)> HiddenItems = new();

    public Dictionary<(int parent, short depth), float[]> DepthMult = new();

    public class OverlapNode
    {
        public int CharacterId;
        public string Name;
        public List<(int parent, short depth, int child)> Keys = new();
        public List<OverlapNode> Children = new();
        public int Count => Keys.Count;
    }

    public bool DisplayTreeTruncated { get; private set; }

    public List<OverlapNode> BuildDisplayTree(int maxDepth = 3)
    {
        int total = 0;
        DisplayTreeTruncated = false;
        List<OverlapNode> Walk(NulmSprite sp, int level, HashSet<int> path)
        {
            var result = new List<OverlapNode>();
            if (total > 400) { DisplayTreeTruncated = true; return result; }
            if (level >= maxDepth)
            {
                if (sp.Timeline.Any(fr => fr.Placements.Any(
                        p => _chars.TryGetValue(p.CharacterId, out var cc) && cc.kind == 'p')))
                    DisplayTreeTruncated = true;
                return result;
            }
            var seen = new HashSet<(short, int)>();
            var byChild = new Dictionary<(int, string), OverlapNode>();
            foreach (var fr in sp.Timeline)
                foreach (var p in fr.Placements)
                {
                    if (!_chars.TryGetValue(p.CharacterId, out var c) || c.kind != 'p') continue;
                    if (!seen.Add((p.Depth, p.CharacterId))) continue;
                    string name = StringAt(p.NameId);
                    if (!byChild.TryGetValue((p.CharacterId, name), out var node))
                    {
                        node = new OverlapNode { CharacterId = p.CharacterId, Name = name };
                        byChild[(p.CharacterId, name)] = node;
                        result.Add(node);
                        total++;
                    }
                    node.Keys.Add((sp.CharacterId, p.Depth, p.CharacterId));
                }
            foreach (var node in result)
            {
                var child = (NulmSprite)_chars[node.CharacterId].obj;
                if (path.Add(child.CharacterId))
                {
                    node.Children = Walk(child, level + 1, path);
                    path.Remove(child.CharacterId);
                }
            }
            result.Sort((a, b) => a.Keys.Min(k => k.depth).CompareTo(b.Keys.Min(k => k.depth)));
            return result;
        }
        return Walk(_rootSprite, 0, new HashSet<int> { _rootSprite.CharacterId });
    }

    private void BuildTextShapes()
    {
        foreach (var tx in Movie.Texts)
        {
            string raw = tx.TextId >= 0 && tx.TextId < Movie.Strings.Count ? Movie.Strings[tx.TextId] : "";
            string text = StripMarkup(raw);
            if (text.Trim().Length == 0) continue;
            RenderTextShape(tx, text);
        }
    }

    private readonly Dictionary<int, (int atlasId, string text)> _textState = new();

    public bool IsTextCharacter(int characterId) => Movie.TextCharacterIds.Contains(characterId);

    public bool SetTextContent(int characterId, string text)
    {
        var tx = Movie.Texts.FirstOrDefault(t => t.CharacterId == characterId);
        if (tx == null) return false;
        text ??= "";
        if (_textState.TryGetValue(characterId, out var st) && st.text == text) return true;
        RenderTextShape(tx, text);
        return true;
    }

    public bool SetItemText(DisplayItem item, string text, string slotKey, bool natural = false)
    {
        var tx = Movie.Texts.FirstOrDefault(t => t.CharacterId == item.CharacterId);
        if (tx == null) return false;
        text ??= "";
        if (item.TextShape != null && item.TextValue == text) return true;
        if (item.TextAtlasId < 0 && slotKey != null && _textSlots.TryGetValue(slotKey, out var slot))
            item.TextAtlasId = slot;
        var (shape, atlasId) = MakeTextShape(tx, text, item.TextAtlasId, natural);
        item.TextShape = shape;
        item.TextValue = text;
        item.TextAtlasId = atlasId;
        if (slotKey != null) _textSlots[slotKey] = atlasId;
        return true;
    }

    private readonly Dictionary<string, int> _textSlots = new();

    private void RenderTextShape(NulmText tx, string text)
    {
        int reuse = _textState.TryGetValue(tx.CharacterId, out var prev) ? prev.atlasId : -1;
        var (shape, atlasId) = MakeTextShape(tx, text, reuse);
        _textState[tx.CharacterId] = (atlasId, text);
        _chars[tx.CharacterId] = ('s', shape);
    }

    private (NulmShape shape, int atlasId) MakeTextShape(NulmText tx, string text, int reuseAtlasId,
                                                         bool natural = false)
    {
        string raw = tx.TextId >= 0 && tx.TextId < Movie.Strings.Count ? Movie.Strings[tx.TextId] : "";
        string face = MatchAttr(raw, "face") ?? "MS Gothic";
        float size = float.TryParse(MatchAttr(raw, "size"), out var fs) && fs > 0
            ? fs : (tx.Size > 0 ? tx.Size : 24);
        var color = Color.White;
        string colHex = MatchAttr(raw, "color");
        if (colHex is ['#', ..] && int.TryParse(colHex[1..],
                System.Globalization.NumberStyles.HexNumber, null, out var cv))
            color = Color.FromArgb(255, (cv >> 16) & 255, (cv >> 8) & 255, cv & 255);
        string alignAttr = MatchAttr(raw, "align");
        int align = alignAttr == "center" ? 2 : alignAttr == "right" ? 1
                  : alignAttr == "left" ? 0 : tx.Align;

        float[] box = tx.BoundsId >= 0 && tx.BoundsId < Movie.Bounds.Count
            ? Movie.Bounds[tx.BoundsId] : null;
        int w, h;
        bool singleLine = !text.Contains('\n');
        if (box != null)
        {
            w = Math.Max(2, (int)MathF.Ceiling(box[2] - box[0]));
            h = Math.Max(2, (int)MathF.Ceiling(box[3] - box[1]));
        }
        else
        {
            using var meas = Graphics.FromHwnd(IntPtr.Zero);
            using var mf = MakeFont(face, size);
            var sz = meas.MeasureString(text.Length > 0 ? text : " ", mf);
            w = Math.Max(2, (int)MathF.Ceiling(sz.Width));
            h = Math.Max(2, (int)MathF.Ceiling(sz.Height));
            box = new[] { -w / 2f, -h / 2f, w / 2f, h / 2f };
        }

        int logical = Movie.ResolveFontLogical(tx.FontIndex);
        var bf = BitmapFont.SelectJp(logical, size);
        if (bf != null && !bf.CoverageOk(text))
            bf = BitmapFont.FirstWithCoverage(text) ?? bf;

        if (natural && singleLine && text.Trim().Length > 0)
        {
            float natW;
            if (bf != null && bf.CoverageOk(text))
                natW = bf.MeasureWidth(text, size);
            else
            {
                using var meas = Graphics.FromHwnd(IntPtr.Zero);
                using var mf = MakeFont(face, size);
                natW = meas.MeasureString(text, mf).Width;
            }
            natW += tx.Outline * 2;
            if (natW > w)
            {
                w = (int)MathF.Ceiling(natW);
                box = new[] { box[0], box[1], box[0] + w, box[3] };
            }
        }

        uint[] px = null;
        int texPadBottom = 0;
        if (text.Trim().Length > 0)
        {
            float lineBox = logical == 0 && !tx.Multiline && singleLine ? size * 0.75f : -1f;
            if (bf != null && bf.CoverageOk(text))
            {
                if (lineBox > 0)
                {
                    float cellBottom = (h - lineBox) / 2f + bf.FontSizePx * (size / bf.FontPoint);
                    texPadBottom = (int)MathF.Ceiling(Math.Max(0f, cellBottom - h + tx.Outline));
                }
                var edge = 0.299f * color.R + 0.587f * color.G + 0.114f * color.B < 100f
                    ? Color.White : Color.Black;
                px = bf.RenderBox(text, size, color, align, w, h, tx.Outline, lineBox, texPadBottom, edge);
            }
        }
        if (px == null)
        {
            if (singleLine && text.Trim().Length > 0)
            {
                using var meas = Graphics.FromHwnd(IntPtr.Zero);
                using var mf = MakeFont(face, size);
                float tw = meas.MeasureString(text, mf).Width;
                if (tw > w) size = Math.Max(8f, size * w / tw);
            }
            using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            if (text.Trim().Length > 0)
            {
                using var g = Graphics.FromImage(bmp);
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                using var font = MakeFont(face, size);
                using var brush = new SolidBrush(color);
                using var sf = new StringFormat
                {
                    Alignment = align == 2 ? StringAlignment.Center
                              : align == 1 ? StringAlignment.Far : StringAlignment.Near,
                    LineAlignment = StringAlignment.Center,
                };
                if (singleLine) sf.FormatFlags |= StringFormatFlags.NoWrap;
                g.DrawString(text, font, brush, new RectangleF(0, 0, w, h), sf);
            }
            var bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly,
                                  PixelFormat.Format32bppPArgb);
            px = new uint[w * h];
            try
            {
                var asInt = System.Runtime.CompilerServices.Unsafe.As<int[]>(px);
                for (int y = 0; y < h; y++)
                    Marshal.Copy(bd.Scan0 + y * bd.Stride, asInt, y * w, w);
            }
            finally { bmp.UnlockBits(bd); }
        }

        int texH = h + texPadBottom;
        int atlasId;
        if (reuseAtlasId >= 0 && reuseAtlasId < Atlases.Count)
        {
            atlasId = reuseAtlasId;
            Atlases[atlasId] = new AtlasImage { Pixels = px, Width = w, Height = texH, Source = AtlasSource.Text };
        }
        else
        {
            atlasId = Atlases.Count;
            Atlases.Add(new AtlasImage { Pixels = px, Width = w, Height = texH, Source = AtlasSource.Text });
        }

        var shape = new NulmShape { CharacterId = tx.CharacterId, BoundsId = tx.BoundsId };
        shape.Graphics.Add(new NulmGraphic
        {
            AtlasId = atlasId,
            FillType = 0,
            UvNormalized = false,
            Verts = new[]
            {
                new[] { box[0], box[1], 0f, 0f },
                new[] { box[2], box[1], (float)w, 0f },
                new[] { box[2], box[3] + texPadBottom, (float)w, (float)texH },
                new[] { box[0], box[3] + texPadBottom, 0f, (float)texH },
            },
            Indices = new ushort[] { 0, 1, 2, 0, 2, 3 },
        });
        return (shape, atlasId);
    }

    public (NulmPlayback owner, DisplayItem item) FindTextItem(Instance from = null, string name = null)
    {
        (NulmPlayback owner, DisplayItem item) first = (null, null);
        var queue = new Queue<(NulmPlayback pb, Instance inst)>();
        queue.Enqueue((this, from ?? _root));
        while (queue.Count > 0)
        {
            var (pb, inst) = queue.Dequeue();
            foreach (var d in inst.Display.Values)
            {
                if (pb.IsTextCharacter(d.CharacterId))
                {
                    if (name != null && d.Name == name) return (pb, d);
                    if (first.item == null) first = (pb, d);
                }
                if (d.External != null) queue.Enqueue((d.External, d.External._root));
                else if (d.Child != null) queue.Enqueue((pb, d.Child));
            }
        }
        return first;
    }

    private readonly HashSet<int> _solidFillShapes = new();

    private void ConvertSolidFills()
    {
        var atlasByColor = new Dictionary<int, int>();
        foreach (var sh in Movie.Shapes)
            foreach (var g in sh.Graphics)
            {
                if (g.FillType != 0 || g.AtlasId < Atlases.Count || g.AtlasId >= Movie.Colors.Count)
                    continue;
                if (!atlasByColor.TryGetValue(g.AtlasId, out int atlas))
                {
                    var c = Movie.Colors[g.AtlasId];
                    float a = Math.Clamp(c[3], 0f, 1f);
                    uint A = (uint)MathF.Round(a * 255);
                    uint R = (uint)MathF.Round(Math.Clamp(c[0], 0f, 1f) * a * 255);
                    uint G = (uint)MathF.Round(Math.Clamp(c[1], 0f, 1f) * a * 255);
                    uint B = (uint)MathF.Round(Math.Clamp(c[2], 0f, 1f) * a * 255);
                    atlas = Atlases.Count;
                    Atlases.Add(new AtlasImage { Pixels = new[] { (A << 24) | (R << 16) | (G << 8) | B },
                        Width = 1, Height = 1, Source = AtlasSource.SolidColor });
                    atlasByColor[g.AtlasId] = atlas;
                }
                g.AtlasId = atlas;
                _solidFillShapes.Add(sh.CharacterId);
            }
    }

    public IReadOnlyList<int> RuntimeSlotCharacters => _runtimeSlots;
    private readonly List<int> _runtimeSlots = new();
    private readonly HashSet<int> _runtimeSlotSet = new();
    private readonly Dictionary<int, NulmShape> _slotOriginals = new();

    private void ReplaceRuntimeSlots()
    {
        bool FullUv(NulmGraphic g, out float[] bb)
        {
            float u0 = float.MaxValue, v0 = float.MaxValue, u1 = float.MinValue, v1 = float.MinValue;
            bb = new float[4] { float.MaxValue, float.MaxValue, float.MinValue, float.MinValue };
            foreach (var v in g.Verts)
            {
                u0 = Math.Min(u0, v[2]); u1 = Math.Max(u1, v[2]);
                v0 = Math.Min(v0, v[3]); v1 = Math.Max(v1, v[3]);
                bb[0] = Math.Min(bb[0], v[0]); bb[2] = Math.Max(bb[2], v[0]);
                bb[1] = Math.Min(bb[1], v[1]); bb[3] = Math.Max(bb[3], v[1]);
            }
            if (g.Verts.Length == 0) return false;
            if (!g.UvNormalized && g.AtlasId >= 0 && g.AtlasId < Atlases.Count)
            {
                u0 /= Atlases[g.AtlasId].Width; u1 /= Atlases[g.AtlasId].Width;
                v0 /= Atlases[g.AtlasId].Height; v1 /= Atlases[g.AtlasId].Height;
            }
            return u0 <= 0.02f && v0 <= 0.02f && u1 >= 0.98f && v1 >= 0.98f;
        }

        var partialAtlas = new HashSet<int>();
        foreach (var sh in Movie.Shapes)
            foreach (var g in sh.Graphics)
                if (!FullUv(g, out _))
                    partialAtlas.Add(g.AtlasId);

        foreach (var sh in Movie.Shapes)
        {
            if (sh.Graphics.Count == 0 || _solidFillShapes.Contains(sh.CharacterId)) continue;
            bool allSlots = true;
            float[] bbox = { float.MaxValue, float.MaxValue, float.MinValue, float.MinValue };
            foreach (var g in sh.Graphics)
            {
                bool full = FullUv(g, out var bb);
                bool invalid = g.AtlasId < 0 || g.AtlasId >= Atlases.Count;
                if (!(invalid || (full && partialAtlas.Contains(g.AtlasId)))) { allSlots = false; break; }
                bbox[0] = Math.Min(bbox[0], bb[0]); bbox[1] = Math.Min(bbox[1], bb[1]);
                bbox[2] = Math.Max(bbox[2], bb[2]); bbox[3] = Math.Max(bbox[3], bb[3]);
            }
            if (!allSlots || bbox[0] > bbox[2]) continue;

            _runtimeSlots.Add(sh.CharacterId);
            _runtimeSlotSet.Add(sh.CharacterId);
            _slotOriginals[sh.CharacterId] = sh;
            _chars[sh.CharacterId] = ('s', MakePlaceholderShape(sh.CharacterId, bbox));
        }
    }

    public static bool ShowRuntimeSlotMarkers;

    private readonly Dictionary<(int Char, string Key), int> _slotFeedAtlas = new();

    public bool IsSlotCandidate(int characterId)
        => _runtimeSlots.Contains(characterId) || _solidFillShapes.Contains(characterId);

    public const int SlotRtW = 960, SlotRtH = 540;

    public bool TryMarkRuntimeSlot(int characterId)
    {
        if (IsSlotCandidate(characterId)) return true;
        if (!_chars.TryGetValue(characterId, out var c) || c.kind != 's') return false;
        var sh = (NulmShape)c.obj;
        if (sh.Graphics.Count == 0) return false;
        float[] bbox = { float.MaxValue, float.MaxValue, float.MinValue, float.MinValue };
        foreach (var g in sh.Graphics)
            foreach (var v in g.Verts)
            {
                bbox[0] = Math.Min(bbox[0], v[0]); bbox[1] = Math.Min(bbox[1], v[1]);
                bbox[2] = Math.Max(bbox[2], v[0]); bbox[3] = Math.Max(bbox[3], v[1]);
            }
        if (bbox[0] > bbox[2]) return false;
        _runtimeSlots.Add(characterId);
        _runtimeSlotSet.Add(characterId);
        _slotOriginals[characterId] = sh;
        _chars[characterId] = ('s', MakePlaceholderShape(characterId, bbox));
        return true;
    }

    public bool FeedRuntimeSlot(DisplayItem item, string key, Func<int, int, uint[]> render)
    {
        if (item == null || !IsSlotCandidate(item.CharacterId)) return false;
        NulmShape orig;
        if (!_slotOriginals.TryGetValue(item.CharacterId, out orig))
        {
            if (!_chars.TryGetValue(item.CharacterId, out var c) || c.kind != 's') return false;
            orig = (NulmShape)c.obj;
        }
        if (orig.Graphics.Count == 0) return false;

        int w = SlotRtW, h = SlotRtH;
        if (!_slotFeedAtlas.TryGetValue((0, key), out int atlasId))
        {
            atlasId = Atlases.Count;
            Atlases.Add(new AtlasImage { Pixels = new uint[w * h], Width = w, Height = h, Source = AtlasSource.Placeholder });
            _slotFeedAtlas[(0, key)] = atlasId;
        }
        if (item.TextAtlasId != atlasId || item.TextShape == null)
        {
            var shape = new NulmShape { CharacterId = item.CharacterId };
            foreach (var g in orig.Graphics)
            {
                var verts = new float[g.Verts.Length][];
                for (int i = 0; i < g.Verts.Length; i++)
                {
                    float u = g.Verts[i][2], v = g.Verts[i][3];
                    if (!g.UvNormalized) { u /= 1920f; v /= 1080f; }
                    verts[i] = new[] { g.Verts[i][0], g.Verts[i][1], u, v };
                }
                shape.Graphics.Add(new NulmGraphic
                {
                    AtlasId = atlasId,
                    FillType = 0,
                    UvNormalized = true,
                    Verts = verts,
                    Indices = (ushort[])g.Indices.Clone(),
                });
            }
            item.TextShape = shape;
            item.TextAtlasId = atlasId;
        }
        var px = render(w, h);
        if (px == null) return false;
        Array.Copy(px, Atlases[atlasId].Pixels, Math.Min(px.Length, w * h));
        return true;
    }

    private NulmShape MakePlaceholderShape(int characterId, float[] bbox)
    {
        int w = Math.Clamp((int)MathF.Ceiling(bbox[2] - bbox[0]), 8, 2048);
        int h = Math.Clamp((int)MathF.Ceiling(bbox[3] - bbox[1]), 8, 2048);
        uint[] px;
        using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb))
        {
            if (ShowRuntimeSlotMarkers)
            {
                using var g = Graphics.FromImage(bmp);
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using var fill = new SolidBrush(Color.FromArgb(36, 128, 128, 128));
                g.FillRectangle(fill, 0, 0, w, h);
                using var pen = new Pen(Color.FromArgb(140, 150, 150, 150), Math.Max(1f, Math.Min(w, h) / 100f))
                    { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash };
                g.DrawRectangle(pen, pen.Width / 2, pen.Width / 2, w - pen.Width, h - pen.Width);
                if (w >= 96 && h >= 40)
                {
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                    float fs = Math.Clamp(Math.Min(w, h) / 8f, 10f, 28f);
                    using var font = new Font(FontFamily.GenericSansSerif, fs, GraphicsUnit.Pixel);
                    using var brush = new SolidBrush(Color.FromArgb(170, 150, 150, 150));
                    using var sf = new StringFormat
                        { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                    g.DrawString($"ゲームが差し込む画像\n(ch {characterId})", font, brush,
                                 new RectangleF(0, 0, w, h), sf);
                }
            }
            var bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly,
                                  PixelFormat.Format32bppPArgb);
            px = new uint[w * h];
            try
            {
                var asInt = System.Runtime.CompilerServices.Unsafe.As<int[]>(px);
                for (int y = 0; y < h; y++)
                    Marshal.Copy(bd.Scan0 + y * bd.Stride, asInt, y * w, w);
            }
            finally { bmp.UnlockBits(bd); }
        }

        int atlasId = Atlases.Count;
        Atlases.Add(new AtlasImage { Pixels = px, Width = w, Height = h, Source = AtlasSource.Placeholder });
        var shape = new NulmShape { CharacterId = characterId };
        shape.Graphics.Add(new NulmGraphic
        {
            AtlasId = atlasId,
            FillType = 0,
            UvNormalized = false,
            Verts = new[]
            {
                new[] { bbox[0], bbox[1], 0f, 0f },
                new[] { bbox[2], bbox[1], (float)w, 0f },
                new[] { bbox[2], bbox[3], (float)w, (float)h },
                new[] { bbox[0], bbox[3], 0f, (float)h },
            },
            Indices = new ushort[] { 0, 1, 2, 0, 2, 3 },
        });
        return shape;
    }

    private static Font MakeFont(string face, float sizePx)
    {
        try { return new Font(face, sizePx, GraphicsUnit.Pixel); }
        catch { return new Font(FontFamily.GenericSansSerif, sizePx, GraphicsUnit.Pixel); }
    }

    private static string MatchAttr(string html, string attr)
    {
        var m = System.Text.RegularExpressions.Regex.Match(
            html, attr + "\\s*=\\s*\"([^\"]*)\"",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : null;
    }

    private static string StripMarkup(string html)
    {
        string s = System.Text.RegularExpressions.Regex.Replace(
            html, "<br\\s*/?>|</p>", "\n",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        s = System.Text.RegularExpressions.Regex.Replace(s, "<[^>]*>", "");
        s = s.Replace("&lt;", "<").Replace("&gt;", ">").Replace("&quot;", "\"")
             .Replace("&apos;", "'").Replace("&nbsp;", " ").Replace("&amp;", "&");
        return s.TrimEnd('\n');
    }

    public string LabelName(NulmLabel l)
        => l.NameId >= 0 && l.NameId < Movie.Strings.Count ? Movie.Strings[l.NameId] : $"#{l.NameId}";

    private static AtlasImage ToAtlasPixels(uint[] px, int width, int height, int layer)
    {
        const int chunk = 1 << 18;
        Parallel.For(0, (px.Length + chunk - 1) / chunk, c0 =>
        {
            int end = Math.Min(px.Length, (c0 + 1) * chunk);
            for (int i = c0 * chunk; i < end; i++)
            {
                uint c = px[i];
                uint a = c >> 24;
                if (a == 255) continue;
                if (a == 0) { px[i] = 0; continue; }
                uint r = ((c >> 16) & 255) * a / 255;
                uint g = ((c >> 8) & 255) * a / 255;
                uint b = (c & 255) * a / 255;
                px[i] = (a << 24) | (r << 16) | (g << 8) | b;
            }
        });
        return new AtlasImage { Pixels = px, Width = width, Height = height, Layer = layer };
    }

    private static AtlasImage ToAtlas(NutexbFile nx, int layer)
        => ToAtlasPixels(nx.DecodeLayerPixels(layer), nx.Width, nx.Height, layer);

    private static List<AtlasImage> NutAtlases(NutFile nut)
    {
        var list = new List<AtlasImage>();
        foreach (var (t, i) in nut.Textures.Select((t, i) => (t, i)).OrderBy(x => x.t.GidxId))
            list.Add(ToAtlasPixels(nut.DecodePixels(i), t.Width, t.Height, t.GidxId));
        return list;
    }

    private void LoadAtlasesFromNuts(List<byte[]> nuts)
    {
        var layers = new List<AtlasImage>();
        foreach (var bytes in nuts)
            layers.AddRange(NutAtlases(NutFile.Parse(bytes, ".ddp 内の .nut")));
        foreach (var atlas in Movie.Atlases)
        {
            if (layers.Count == 0)
                throw new InvalidDataException("アトラステクスチャが .ddp 内にありません");
            Atlases.Add(layers[Math.Min(atlas.Id, layers.Count - 1)]);
        }
        if (Atlases.Count == 0)
            Atlases.AddRange(layers);
    }

    private void LoadAtlases(string nulmPath)
    {
        string basePath = Path.Combine(
            Path.GetDirectoryName(nulmPath) ?? ".",
            Path.GetFileNameWithoutExtension(nulmPath));
        string folder = Path.GetDirectoryName(nulmPath) ?? ".";
        List<AtlasImage> sibling = null;

        List<AtlasImage> LoadSibling()
        {
            if (sibling != null) return sibling;
            string p = basePath + ".nutexb";
            if (File.Exists(p))
            {
                var nx = NutexbFile.Load(p);
                sibling = new List<AtlasImage>();
                for (int i = 0; i < nx.ArrayCount; i++)
                    sibling.Add(ToAtlas(nx, i));
                return sibling;
            }
            string pn = basePath + ".nut";
            if (File.Exists(pn))
                return sibling = NutAtlases(NutFile.Load(pn));
            var loose = Directory.GetFiles(folder, "*.nut");
            if (loose.Length > 0)
            {
                Array.Sort(loose, StringComparer.OrdinalIgnoreCase);
                sibling = new List<AtlasImage>();
                foreach (var lf in loose)
                    sibling.AddRange(NutAtlases(NutFile.Load(lf)));
                return sibling;
            }
            throw new FileNotFoundException($"アトラステクスチャが見つかりません: {p} / {pn}");
        }

        foreach (var atlas in Movie.Atlases)
        {
            string name = atlas.NameId >= 0 && atlas.NameId < Movie.Strings.Count ? Movie.Strings[atlas.NameId] : "";
            AtlasImage img = null;
            if (!string.IsNullOrEmpty(name))
            {
                string stem = Path.GetFileNameWithoutExtension(name);
                foreach (var cand in new[] { Path.Combine(folder, stem + ".nutexb"), Path.Combine(folder, stem + ".nut"), Path.Combine(folder, name) })
                {
                    if (File.Exists(cand))
                    {
                        img = cand.EndsWith(".nut", StringComparison.OrdinalIgnoreCase)
                            ? NutAtlases(NutFile.Load(cand)).FirstOrDefault()
                            : ToAtlas(NutexbFile.Load(cand), 0);
                        break;
                    }
                }
            }
            if (img == null)
            {
                var layers = LoadSibling();
                img = layers[Math.Min(atlas.Id, layers.Count - 1)];
            }
            Atlases.Add(img);
        }
        if (Atlases.Count == 0)
        {
            try { Atlases.AddRange(LoadSibling()); }
            catch (FileNotFoundException) { }
        }
    }

    public int FrameCount => _rootSprite.Timeline.Count;
    public int RootCharacterId => _rootSprite.CharacterId;
    public int CurrentFrame => _root.Frame;

    public IEnumerable<(string name, NulmSprite sprite, int frame, bool isRoot)> AllLabels()
    {
        foreach (var sp in Movie.Sprites.OrderByDescending(s => s == _rootSprite))
            foreach (var l in sp.Labels)
                yield return (LabelName(l), sp, l.StartFrame, sp == _rootSprite);
    }


    private float[] PlacementTransform(NulmPlacement p)
    {
        uint reference = ((uint)(ushort)p.PosId << 16) | p.PosFlags;
        if (reference == 0xFFFFFFFF) return null;
        if (reference >= 0x80000000)
        {
            int i = (int)(reference - 0x80000000);
            if (i < Movie.Positions.Count)
            {
                var pos = Movie.Positions[i];
                return new[] { 1f, 0, 0, 1, pos[0], pos[1] };
            }
            return new[] { 1f, 0, 0, 1, 0, 0 };
        }
        if (reference < Movie.Transforms.Count)
        {
            var t = Movie.Transforms[(int)reference];
            return new[] { t[0], t[1], t[2], t[3], t[4], t[5] };
        }
        return new[] { 1f, 0, 0, 1, 0, 0 };
    }

    private static void MarkDead(DisplayItem d)
    {
        if (d == null || d.Dead) return;
        d.Dead = true;
        if (d.External != null || d.Child == null) return;
        foreach (var child in d.Child.Display.Values) MarkDead(child);
    }

    private void ApplyFrame(Instance inst, NulmFrame fr)
    {
        foreach (var r in fr.Removals)
        {
            if (inst.Display.TryGetValue(r.depth, out var gone)) MarkDead(gone);
            inst.Display.Remove(r.depth);
        }
        foreach (var p in fr.Placements)
        {
            if ((p.Flags & 2) != 0 && inst.Display.TryGetValue(p.Depth, out var d))
            {
                var xf = PlacementTransform(p);
                if (xf != null) d.Xf = xf;
                if (p.ColorMultId >= 0) d.Mult = p.ColorMultId;
                if (p.ColorAddId >= 0) d.Add = p.ColorAddId;
                if (p.Blend != 0) d.Blend = p.Blend;
                d.Name ??= StringAt(p.NameId);
                if ((p.Flags & 1) != 0 && p.CharacterId > 0 && p.CharacterId != d.CharacterId)
                {
                    d.CharacterId = p.CharacterId;
                    d.TextShape = null;
                    d.TextValue = null;
                    if (d.Child != null && d.External == null)
                        foreach (var old in d.Child.Display.Values) MarkDead(old);
                    if (_chars.TryGetValue(p.CharacterId, out var c) && c.kind == 'p')
                    {
                        d.Child = SpawnChild(ResolveAttach((NulmSprite)c.obj, d.Name));
                        d.JustPlaced = true;
                    }
                    else
                    {
                        d.Child = null;
                    }
                }
            }
            else if ((p.Flags & 1) != 0)
            {
                var dn = new DisplayItem
                {
                    CharacterId = p.CharacterId,
                    Xf = PlacementTransform(p) ?? new[] { 1f, 0, 0, 1, 0, 0 },
                    Mult = p.ColorMultId,
                    Add = p.ColorAddId,
                    Blend = p.Blend,
                    ClipDepth = p.ClipDepth,
                    Name = StringAt(p.NameId),
                };
                if (_chars.TryGetValue(p.CharacterId, out var c) && c.kind == 'p')
                {
                    dn.Child = SpawnChild(ResolveAttach((NulmSprite)c.obj, dn.Name));
                    dn.JustPlaced = true;
                }
                if (inst.Display.TryGetValue(p.Depth, out var replaced)) MarkDead(replaced);
                inst.Display[p.Depth] = dn;
            }
        }
    }

    private NulmSprite ResolveAttach(NulmSprite sp, string name)
    {
        if (string.IsNullOrEmpty(name) || sp.Timeline.Any(fr => fr.Placements.Count > 0))
            return sp;
        int cut = name.Length;
        while (cut > 0 && char.IsAsciiDigit(name[cut - 1])) cut--;
        if (cut == name.Length) return sp;
        string num = name[cut..];
        foreach (var cand in Movie.Sprites)
        {
            if (cand == sp || cand.NameId <= 0 || cand.NameId >= Movie.Strings.Count) continue;
            string en = Movie.Strings[cand.NameId];
            if (en.Length == 0 || en.StartsWith("__Packages", StringComparison.Ordinal)) continue;
            int ec = en.Length;
            while (ec > 0 && char.IsAsciiDigit(en[ec - 1])) ec--;
            if (en[ec..] != num) continue;
            if (!cand.Timeline.Any(fr => fr.Placements.Count > 0)) continue;
            return cand;
        }
        return sp;
    }

    private Instance SpawnChild(NulmSprite sprite)
    {
        var child = new Instance { Sprite = sprite };
        var tl = sprite.Timeline;
        int start = Pinned.TryGetValue(sprite, out var pf) ? Math.Min(pf, tl.Count - 1) : 0;
        SeekInstance(child, start);
        if (start >= 0 && start < tl.Count)
            ExecuteFrameActions(child, tl[start]);
        return child;
    }

    private void SeekInstance(Instance inst, int frame)
    {
        var old = inst.Display.Count > 0 ? new Dictionary<short, DisplayItem>(inst.Display) : null;
        inst.Display.Clear();
        inst.Stopped = false;
        var tl = inst.Sprite.Timeline;
        for (int i = 0; i <= Math.Min(frame, tl.Count - 1); i++)
            ApplyFrame(inst, tl[i]);
        inst.Frame = tl.Count > 0 ? Math.Min(frame, tl.Count - 1) : 0;

        if (old == null) return;
        foreach (var kv in inst.Display)
        {
            if (!old.TryGetValue(kv.Key, out var prev) || prev.CharacterId != kv.Value.CharacterId)
                continue;
            kv.Value.External = prev.External;
            kv.Value.Visible = prev.Visible;
            kv.Value.TextShape = prev.TextShape;
            kv.Value.TextValue = prev.TextValue;
            kv.Value.TextAtlasId = prev.TextAtlasId;
            if (prev.Child != null && kv.Value.Child != null)
            {
                kv.Value.Child = prev.Child;
                kv.Value.JustPlaced = false;
            }
            else if (prev.Child != null && prev.External == null)
            {
                foreach (var goneChild in prev.Child.Display.Values) MarkDead(goneChild);
            }
            old.Remove(kv.Key);
        }
        foreach (var gone in old.Values) MarkDead(gone);
    }

    private string StringAt(int id)
    {
        if (id <= 0 || id >= Movie.Strings.Count) return null;
        var s = Movie.Strings[id];
        return s.Length == 0 ? null : s;
    }

    private void ExecuteFrameActions(Instance inst, NulmFrame fr, int guard = 0)
    {
        foreach (int id in fr.ActionIds)
        {
            if (id < 0 || id >= Movie.Scripts.Count) continue;
            var sc = Movie.Scripts[id];

            if (sc.Stop && !SkippedStops.Contains(fr)) inst.Stopped = true;
            if (sc.Play) inst.Stopped = false;

            if (sc.Gotos.Count > 0)
            {
                var tl = inst.Sprite.Timeline;
                int Resolve((int LabelId, int Frame) g)
                {
                    if (g.LabelId >= 0)
                    {
                        var lbl = inst.Sprite.Labels.FirstOrDefault(l => l.NameId == g.LabelId);
                        return lbl?.StartFrame ?? -1;
                    }
                    return g.Frame;
                }
                int target;
                if (!sc.Conditional)
                    target = Resolve(sc.Gotos[0]);
                else
                {
                    bool skip = IgnoreStops || IgnoreStopSprites.Contains(inst.Sprite) ||
                                SkippedStops.Contains(fr);
                    int forward = sc.Gotos.Select(Resolve)
                        .Where(t => t > inst.Frame).DefaultIfEmpty(-1).Max();
                    if (skip && forward >= 0)
                        target = forward;
                    else
                    {
                        inst.Stopped = true;
                        target = -1;
                    }
                }
                if (target >= 0 && target < tl.Count)
                {
                    SeekInstance(inst, target);
                    if (guard < 4)
                        ExecuteFrameActions(inst, tl[target], guard + 1);
                }
            }
        }
    }

    private void StepInstance(Instance inst, bool isRoot)
    {
        var tl = inst.Sprite.Timeline;
        if (tl.Count == 0) return;

        bool ignoreStop = IgnoreStopSprites.Contains(inst.Sprite) ||
                          (IgnoreStops && !Pinned.ContainsKey(inst.Sprite));
        if (!inst.Stopped || ignoreStop)
        {
            int start = 0, end = tl.Count;
            if (!ignoreStop && HoldsState(inst.Sprite))
            {
                start = Math.Clamp(
                    StateStartAt(inst.Sprite,
                        Pinned.TryGetValue(inst.Sprite, out int pf) ? pf : inst.Frame),
                    0, tl.Count - 1);
                end = Math.Clamp(StateEndAt(inst.Sprite, start, tl.Count), start + 1, tl.Count);
            }

            int next = inst.Frame + 1;
            if (next >= end)
            {
                if (!isRoot || end < tl.Count || start > 0)
                {
                    SeekInstance(inst, start);
                    ExecuteFrameActions(inst, tl[start]);
                }
            }
            else
            {
                inst.Frame = next;
                ApplyFrame(inst, tl[next]);
                ExecuteFrameActions(inst, tl[next]);
            }
        }

        foreach (var d in inst.Display.Values.ToList())
        {
            if (d.Child != null && !d.JustPlaced)
                StepInstance(d.Child, false);
            d.JustPlaced = false;
        }
    }

    public void Seek(int frame)
    {
        var rtl = _rootSprite.Timeline;
        int start = Pinned.TryGetValue(_rootSprite, out var pf) ? Math.Min(pf, rtl.Count - 1) : 0;
        foreach (var d in _root.Display.Values) MarkDead(d);
        _root.Display.Clear();
        SeekInstance(_root, start);
        if (start >= 0 && start < rtl.Count)
            ExecuteFrameActions(_root, rtl[start]);
        GlobalFrame = 0;
        for (int i = 0; i < frame; i++)
        {
            _root.Stopped = false;
            Step();
        }
    }

    public void Step()
    {
        StepInstance(_root, true);
        GlobalFrame++;
    }

    public void SeekLabel(NulmSprite sprite, int frame)
    {
        Pinned[sprite] = frame;
        bool Visit(Instance inst)
        {
            if (inst.Sprite == sprite)
            {
                SeekInstance(inst, frame);
                var tl = inst.Sprite.Timeline;
                if (frame < tl.Count)
                    ExecuteFrameActions(inst, tl[frame]);
                return true;
            }
            foreach (var d in inst.Display.Values)
                if (d.Child != null && Visit(d.Child))
                    return true;
            return false;
        }
        if (sprite == _rootSprite)
        {
            SeekInstance(_root, frame);
            var tl = _rootSprite.Timeline;
            if (frame < tl.Count)
                ExecuteFrameActions(_root, tl[frame]);
            GlobalFrame = Math.Min(frame, EffectiveFrameCount - 1);
            return;
        }
        Visit(_root);
    }


    public Instance Root => _root;

    public void DrawRoot(uint[] buf, int w, int h, float[] matrix, float alpha, bool additive = false)
    {
        Placeholders.Clear();
        Raster.Begin(buf, w, h, clear: false);
        DrawInstance(_root, matrix, new[] { 1f, 1f, 1f, alpha }, Black, additive);
        Raster.Flush();
    }

    public (NulmPlayback owner, DisplayItem item) FindByName(string name, Instance from = null)
    {
        var queue = new Queue<(NulmPlayback pb, Instance inst)>();
        queue.Enqueue((this, from ?? _root));
        while (queue.Count > 0)
        {
            var (pb, inst) = queue.Dequeue();
            foreach (var d in inst.Display.Values)
            {
                if (d.Name == name) return (pb, d);
                if (d.External != null) queue.Enqueue((d.External, d.External._root));
                else if (d.Child != null) queue.Enqueue((pb, d.Child));
            }
        }
        return (null, null);
    }

    public List<(NulmPlayback owner, DisplayItem item)> FindAllByName(string name, Instance from = null)
    {
        var found = new List<(NulmPlayback, DisplayItem)>();
        var queue = new Queue<(NulmPlayback pb, Instance inst)>();
        queue.Enqueue((this, from ?? _root));
        while (queue.Count > 0)
        {
            var (pb, inst) = queue.Dequeue();
            foreach (var d in inst.Display.Values)
            {
                if (d.Name == name) found.Add((pb, d));
                if (d.External != null) queue.Enqueue((d.External, d.External._root));
                else if (d.Child != null) queue.Enqueue((pb, d.Child));
            }
        }
        return found;
    }

    public int LabelFrame(NulmSprite sp, string label)
    {
        foreach (var l in sp.Labels)
            if (LabelName(l) == label) return l.StartFrame;
        return -1;
    }

    public void GotoInstance(Instance inst, int frame, bool play)
    {
        var tl = inst.Sprite.Timeline;
        if (tl.Count == 0) return;
        frame = Math.Clamp(frame, 0, tl.Count - 1);
        SeekInstance(inst, frame);
        inst.Stopped = !play;
        ExecuteFrameActions(inst, tl[frame]);
        Pinned[inst.Sprite] = frame;
    }


    private float[] ColorOf(int id, float[] def)
        => id >= 0 && id < Movie.Colors.Count ? Movie.Colors[id] : def;

    private static readonly float[] White = { 1, 1, 1, 1 };
    private static readonly float[] Black = { 0, 0, 0, 0 };

    private uint[] _buf;
    private int _bufW, _bufH;
    private Bitmap _bufBmp;

    public void RenderScene(uint[] buf, int w, int h, float scale)
    {
        Placeholders.Clear();
        Raster.Begin(buf, w, h, clear: true);
        DrawInstance(_root,
            new[] { scale, 0f, 0f, scale, -ViewRect.X * scale, -ViewRect.Y * scale }, White, Black);
        Raster.Flush();
    }


    public bool MarkPlaceholders;

    public readonly List<(int characterId, string name, PointF[] quad)> Placeholders = new();

    private bool IsRuntimePlaceholder(NulmShape sh, float[] mult)
    {
        if (_runtimeSlotSet.Contains(sh.CharacterId)) return true;
        if (sh.Graphics.Count != 1) return false;
        var g = sh.Graphics[0];
        if (g.AtlasId < 0 || g.AtlasId >= Atlases.Count) return false;
        var a = Atlases[g.AtlasId];
        if (a.Width > 4 || a.Height > 4 || a.Pixels.Length == 0) return false;

        uint first = a.Pixels[0];
        if (first >> 24 < 250) return false;
        foreach (uint px in a.Pixels)
            if (px != first) return false;
        int lum = (int)(((first >> 16) & 255) * 30 + ((first >> 8) & 255) * 59 + (first & 255) * 11) / 100;
        if (lum < 60) return false;
        if (mult[0] < 0.98f || mult[1] < 0.98f || mult[2] < 0.98f || mult[3] < 0.98f) return false;

        var b = ShapeLocalBounds(sh);
        return b != null && Math.Min(b[2] - b[0], b[3] - b[1]) >= 120f;
    }

    private void RecordPlaceholder(NulmShape sh, float[] m, string name)
    {
        var b = ShapeLocalBounds(sh);
        if (b == null) return;
        var quad = new PointF[4];
        for (int i = 0; i < 4; i++)
        {
            float x = i is 0 or 3 ? b[0] : b[2];
            float y = i < 2 ? b[1] : b[3];
            quad[i] = new PointF(m[0] * x + m[2] * y + m[4], m[1] * x + m[3] * y + m[5]);
        }
        Placeholders.Add((sh.CharacterId, name, quad));
    }

    public Bitmap RenderToBitmap()
    {
        int w = Math.Max(1, (int)MathF.Ceiling(ViewRect.Width));
        int h = Math.Max(1, (int)MathF.Ceiling(ViewRect.Height));
        var buf = new uint[w * h];
        RenderScene(buf, w, h, 1f);
        for (int i = 0; i < buf.Length; i++)
        {
            uint c = buf[i];
            uint a = c >> 24;
            if (a == 0 || a == 255) continue;
            uint r = Math.Min(255, ((c >> 16) & 255) * 255 / a);
            uint g = Math.Min(255, ((c >> 8) & 255) * 255 / a);
            uint b = Math.Min(255, (c & 255) * 255 / a);
            buf[i] = (a << 24) | (r << 16) | (g << 8) | b;
        }
        return BitmapUtil.FromArgb(buf, w, h);
    }

    public Bitmap RenderScaled(int w, int h)
    {
        w = Math.Max(1, w); h = Math.Max(1, h);
        if (_buf == null || _bufW != w || _bufH != h)
        {
            _buf = new uint[w * h];
            _bufW = w; _bufH = h;
            _bufBmp?.Dispose();
            _bufBmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        }
        RenderScene(_buf, w, h, w / Math.Max(1f, ViewRect.Width));

        var bd = _bufBmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try
        {
            var asInt = System.Runtime.CompilerServices.Unsafe.As<int[]>(_buf);
            if (bd.Stride == w * 4)
                Marshal.Copy(asInt, 0, bd.Scan0, w * h);
            else
                for (int y = 0; y < h; y++)
                    Marshal.Copy(asInt, y * w, bd.Scan0 + y * bd.Stride, w);
        }
        finally { _bufBmp.UnlockBits(bd); }
        return _bufBmp;
    }

    private static float[] MatMul(float[] m1, float[] m2) => new[]
    {
        m1[0] * m2[0] + m1[2] * m2[1],
        m1[1] * m2[0] + m1[3] * m2[1],
        m1[0] * m2[2] + m1[2] * m2[3],
        m1[1] * m2[2] + m1[3] * m2[3],
        m1[0] * m2[4] + m1[2] * m2[5] + m1[4],
        m1[1] * m2[4] + m1[3] * m2[5] + m1[5],
    };

    private static readonly SoftRaster Raster = new();

    private const short BlendAdd = 8;

    private void DrawInstance(Instance inst, float[] parent, float[] pMult, float[] pAdd,
                              bool pAdditive = false, string nameHint = null)
    {
        SoftRaster.ClipRegion? savedScissor = null;
        short maskUntil = -1;

        foreach (var kv in inst.Display)
        {
            if (maskUntil >= 0 && kv.Key > maskUntil)
            {
                Raster.Scissor = savedScissor;
                maskUntil = -1;
            }
            var d = kv.Value;
            if (!d.Visible) continue;
            if (!_chars.TryGetValue(d.CharacterId, out var c)) continue;
            if (HiddenItems.Count > 0 &&
                HiddenItems.Contains((inst.Sprite.CharacterId, kv.Key, d.CharacterId))) continue;

            var m = MatMul(parent, d.Xf);
            if (d.ClipDepth > kv.Key)
            {
                if (MeasureMaskRegion(d, m, c) is { } mb)
                {
                    if (maskUntil < 0) savedScissor = Raster.Scissor;
                    maskUntil = d.ClipDepth;
                    if (savedScissor is { } prev)
                        mb = new SoftRaster.ClipRegion
                        {
                            X0 = Math.Max(prev.X0, mb.X0), Y0 = Math.Max(prev.Y0, mb.Y0),
                            X1 = Math.Min(prev.X1, mb.X1), Y1 = Math.Min(prev.Y1, mb.Y1),
                            Edges = prev.Edges == null ? mb.Edges
                                  : mb.Edges == null ? prev.Edges
                                  : prev.Edges.Concat(mb.Edges).ToArray(),
                        };
                    Raster.Scissor = mb;
                }
                continue;
            }
            var mult = ColorOf(d.Mult, White);
            var add = ColorOf(d.Add, Black);
            if (DepthMult.Count > 0 &&
                DepthMult.TryGetValue((inst.Sprite.CharacterId, kv.Key), out var om))
                mult = new[] { mult[0] * om[0], mult[1] * om[1], mult[2] * om[2], mult[3] * om[3] };
            var cm = new[]
            {
                pMult[0] * mult[0], pMult[1] * mult[1], pMult[2] * mult[2],
                pMult[3] * Math.Clamp(mult[3], 0f, 1f),
            };
            var ca = new[]
            {
                pMult[0] * add[0] + pAdd[0], pMult[1] * add[1] + pAdd[1],
                pMult[2] * add[2] + pAdd[2], pAdd[3],
            };
            if (cm[3] <= 0.001f) continue;
            bool additive = pAdditive || d.Blend == BlendAdd;

            if (d.External != null)
            {
                d.External.DrawInstance(d.External._root, m, cm, ca, additive);
                continue;
            }

            if (d.TextShape != null)
                DrawShape(d.TextShape, m, cm, ca, cm[3], additive);
            else if (c.kind == 's')
            {
                var sh = (NulmShape)c.obj;
                if (MarkPlaceholders && IsRuntimePlaceholder(sh, cm))
                    RecordPlaceholder(sh, m, d.Name ?? nameHint);
                else
                    DrawShape(sh, m, cm, ca, cm[3], additive);
            }
            else if (d.Child != null)
                DrawInstance(d.Child, m, cm, ca, additive, d.Name ?? nameHint);
        }
        if (maskUntil >= 0) Raster.Scissor = savedScissor;
    }

    private SoftRaster.ClipRegion? MeasureMaskRegion(
        DisplayItem d, float[] m, (char kind, object obj) c)
    {
        var pts = new List<(float X, float Y)>();
        void AddShape(NulmShape sh, float[] mm)
        {
            foreach (var g in sh.Graphics)
                foreach (var v in g.Verts)
                    pts.Add((mm[0] * v[0] + mm[2] * v[1] + mm[4],
                             mm[1] * v[0] + mm[3] * v[1] + mm[5]));
        }
        void Walk(Instance ins, float[] mm)
        {
            foreach (var di in ins.Display.Values)
            {
                if (!_chars.TryGetValue(di.CharacterId, out var cc)) continue;
                var m2 = MatMul(mm, di.Xf);
                if (cc.kind == 's') AddShape((NulmShape)cc.obj, m2);
                else if (di.Child != null) Walk(di.Child, m2);
            }
        }
        if (c.kind == 's') AddShape((NulmShape)c.obj, m);
        else if (d.Child != null) Walk(d.Child, m);
        if (pts.Count == 0) return null;

        float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
        foreach (var (x, y) in pts)
        {
            if (x < x0) x0 = x;
            if (y < y0) y0 = y;
            if (x > x1) x1 = x;
            if (y > y1) y1 = y;
        }
        return new SoftRaster.ClipRegion { X0 = x0, Y0 = y0, X1 = x1, Y1 = y1, Edges = HullEdges(pts, x0, y0, x1, y1) };
    }

    private static float[] HullEdges(List<(float X, float Y)> pts, float x0, float y0, float x1, float y1)
    {
        const float Eps = 0.05f;
        bool axisAligned = true;
        foreach (var (x, y) in pts)
            if ((Math.Abs(x - x0) > Eps && Math.Abs(x - x1) > Eps) ||
                (Math.Abs(y - y0) > Eps && Math.Abs(y - y1) > Eps))
            { axisAligned = false; break; }
        if (axisAligned) return null;

        var p = pts.Distinct().ToList();
        p.Sort((a, b) => a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y));
        if (p.Count < 3) return null;
        static float Cross((float X, float Y) o, (float X, float Y) a, (float X, float Y) b)
            => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
        var hull = new List<(float X, float Y)>();
        foreach (var pt in p)
        {
            while (hull.Count >= 2 && Cross(hull[^2], hull[^1], pt) <= 0) hull.RemoveAt(hull.Count - 1);
            hull.Add(pt);
        }
        int lower = hull.Count + 1;
        for (int i = p.Count - 2; i >= 0; i--)
        {
            var pt = p[i];
            while (hull.Count >= lower && Cross(hull[^2], hull[^1], pt) <= 0) hull.RemoveAt(hull.Count - 1);
            hull.Add(pt);
        }
        hull.RemoveAt(hull.Count - 1);
        if (hull.Count < 3) return null;

        float area2 = 0;
        for (int i = 0; i < hull.Count; i++)
        {
            var a = hull[i];
            var b = hull[(i + 1) % hull.Count];
            area2 += a.X * b.Y - b.X * a.Y;
        }
        float boxArea = (x1 - x0) * (y1 - y0);
        if (boxArea <= 0 || Math.Abs(area2) * 0.5f >= boxArea * 0.98f) return null;

        float cx = 0, cy = 0;
        foreach (var (x, y) in hull) { cx += x; cy += y; }
        cx /= hull.Count; cy /= hull.Count;
        var edges = new float[hull.Count * 3];
        for (int i = 0; i < hull.Count; i++)
        {
            var (px, py) = hull[i];
            var (qx, qy) = hull[(i + 1) % hull.Count];
            float a = -(qy - py), b = qx - px;
            float cc = -(a * px + b * py);
            if (a * cx + b * cy + cc < 0) { a = -a; b = -b; cc = -cc; }
            edges[i * 3] = a; edges[i * 3 + 1] = b; edges[i * 3 + 2] = cc;
        }
        return edges;
    }

    private void DrawShape(NulmShape shape, float[] m,
                           float[] mult, float[] add, float alpha, bool additive = false)
    {
        if (Atlases.Count == 0) return;
        float mr = Math.Clamp(mult[0], 0f, 4f);
        float mg = Math.Clamp(mult[1], 0f, 4f);
        float mb = Math.Clamp(mult[2], 0f, 4f);
        float ar = Math.Clamp(add[0], -1f, 1f) * 255f;
        float ag = Math.Clamp(add[1], -1f, 1f) * 255f;
        float ab = Math.Clamp(add[2], -1f, 1f) * 255f;
        bool plainColor = mr > 0.996f && mr < 1.004f && mg > 0.996f && mg < 1.004f &&
                          mb > 0.996f && mb < 1.004f &&
                          Math.Abs(ar) < 1f && Math.Abs(ag) < 1f && Math.Abs(ab) < 1f;

        foreach (var gr in shape.Graphics)
        {
            var atlas = Atlases[Math.Clamp(gr.AtlasId, 0, Atlases.Count - 1)];
            float su = gr.UvNormalized ? atlas.Width : 1;
            float sv = gr.UvNormalized ? atlas.Height : 1;
            var idx = gr.Indices;
            var verts = gr.Verts;
            bool wrap = false;
            if (gr.UvNormalized)
                foreach (var v in verts)
                    if (v[2] < -0.01f || v[2] > 1.01f || v[3] < -0.01f || v[3] > 1.01f)
                    {
                        wrap = true;
                        break;
                    }
            for (int i = 0; i + 2 < idx.Length; i += 3)
            {
                float[] p0 = verts[idx[i]], p1 = verts[idx[i + 1]], p2 = verts[idx[i + 2]];
                Raster.Push(atlas,
                    m[0] * p0[0] + m[2] * p0[1] + m[4], m[1] * p0[0] + m[3] * p0[1] + m[5], p0[2] * su, p0[3] * sv,
                    m[0] * p1[0] + m[2] * p1[1] + m[4], m[1] * p1[0] + m[3] * p1[1] + m[5], p1[2] * su, p1[3] * sv,
                    m[0] * p2[0] + m[2] * p2[1] + m[4], m[1] * p2[0] + m[3] * p2[1] + m[5], p2[2] * su, p2[3] * sv,
                    mr, mg, mb, ar, ag, ab, alpha, plainColor, additive, wrap);
            }
        }
    }

    public class DrawCall
    {
        public NulmPlayback Owner;
        public string Key;
        public NulmShape Shape;
        public float[] M;
        public float A;
        public float MR, MG, MB;
        public bool Additive;
    }

    public int CollectDrawCalls(List<DrawCall> list)
        => CollectInstance(list, _root, IdentityMat, White, Black, false, "");

    private int CollectInstance(List<DrawCall> list, Instance inst, float[] parent,
                                float[] pMult, float[] pAdd, bool pAdditive, string path)
    {
        int maskSkips = 0;
        foreach (var kv in inst.Display)
        {
            var d = kv.Value;
            if (!d.Visible) continue;
            if (!_chars.TryGetValue(d.CharacterId, out var c)) continue;
            if (HiddenItems.Count > 0 &&
                HiddenItems.Contains((inst.Sprite.CharacterId, kv.Key, d.CharacterId))) continue;

            var m = MatMul(parent, d.Xf);
            if (d.ClipDepth > kv.Key)
            {
                maskSkips++;
                continue;
            }
            var mult = ColorOf(d.Mult, White);
            var add = ColorOf(d.Add, Black);
            if (DepthMult.Count > 0 &&
                DepthMult.TryGetValue((inst.Sprite.CharacterId, kv.Key), out var om))
                mult = new[] { mult[0] * om[0], mult[1] * om[1], mult[2] * om[2], mult[3] * om[3] };
            var cm = new[]
            {
                pMult[0] * mult[0], pMult[1] * mult[1], pMult[2] * mult[2],
                pMult[3] * Math.Clamp(mult[3], 0f, 1f),
            };
            var ca = new[]
            {
                pMult[0] * add[0] + pAdd[0], pMult[1] * add[1] + pAdd[1],
                pMult[2] * add[2] + pAdd[2], pAdd[3],
            };
            if (cm[3] <= 0.001f) continue;
            bool additive = pAdditive || d.Blend == BlendAdd;

            string key = $"{path}/{inst.Sprite.CharacterId}:{kv.Key}";
            if (d.External != null)
            {
                maskSkips += d.External.CollectInstance(list, d.External._root, m, cm, ca, additive, key + "E");
                continue;
            }

            var shape = d.TextShape ?? (c.kind == 's' ? (NulmShape)c.obj : null);
            if (shape != null)
                list.Add(new DrawCall
                {
                    Owner = this, Key = key, Shape = shape, M = m,
                    A = Math.Clamp(cm[3], 0f, 1f),
                    MR = cm[0], MG = cm[1], MB = cm[2],
                    Additive = additive,
                });
            else if (d.Child != null)
                maskSkips += CollectInstance(list, d.Child, m, cm, ca, additive, key);
        }
        return maskSkips;
    }

    public float[] ShapeBounds(NulmShape sh) => ShapeLocalBounds(sh);

    public Bitmap RenderShapeBitmap(NulmShape sh, float scale)
    {
        var b = ShapeLocalBounds(sh);
        if (b == null) return null;
        int w = Math.Max(1, (int)MathF.Ceiling((b[2] - b[0]) * scale));
        int h = Math.Max(1, (int)MathF.Ceiling((b[3] - b[1]) * scale));
        var buf = new uint[w * h];
        var saved = Raster.Scissor;
        Raster.Scissor = null;
        Raster.Begin(buf, w, h, clear: true);
        DrawShape(sh, new[] { scale, 0f, 0f, scale, -b[0] * scale, -b[1] * scale }, White, Black, 1f);
        Raster.Flush();
        Raster.Scissor = saved;
        for (int i = 0; i < buf.Length; i++)
        {
            uint px = buf[i];
            uint a = px >> 24;
            if (a == 0 || a == 255) continue;
            uint r = Math.Min(255, ((px >> 16) & 255) * 255 / a);
            uint g = Math.Min(255, ((px >> 8) & 255) * 255 / a);
            uint bl = Math.Min(255, (px & 255) * 255 / a);
            buf[i] = (a << 24) | (r << 16) | (g << 8) | bl;
        }
        return BitmapUtil.FromArgb(buf, w, h);
    }

    public void Dispose()
    {
        Atlases.Clear();
        _bufBmp?.Dispose();
        _bufBmp = null;
    }
}
