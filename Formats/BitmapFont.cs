using System.Text.RegularExpressions;

namespace NamcoLumenViewaaa.Formats;

public class BitmapFont
{
    private struct Glyph { public int U, V, W, H; }

    private readonly Dictionary<int, Glyph> _glyphs = new();
    private byte[] _alpha;
    private int _texW, _texH;

    public int FontSizePx { get; private set; }
    public int FontPoint { get; private set; }
    public string Name { get; private set; }

    public static string FontDir;

    private static readonly Dictionary<string, BitmapFont> _cache = new();
    private static readonly object _lock = new();

    private static readonly string[] AllJp = { "jp_30", "jp_32_B", "jp_32_DB", "jp_32_EB", "jp_64" };

    public static BitmapFont SelectJp(int logical, float sizePx)
    {
        string name = sizePx > 40.5f ? "jp_64" : logical switch
        {
            2 => "jp_32_EB",
            3 => "jp_32_B",
            4 => "jp_32_DB",
            _ => "jp_30",
        };
        var f = Get(name);
        if (f != null) return f;
        foreach (string n in AllJp)
            if ((f = Get(n)) != null) return f;
        return null;
    }

    public static BitmapFont FirstWithCoverage(string text)
    {
        foreach (string n in AllJp)
        {
            var f = Get(n);
            if (f != null && f.CoverageOk(text)) return f;
        }
        return null;
    }

    public static BitmapFont Get(string name)
    {
        lock (_lock)
        {
            if (_cache.TryGetValue(name, out var cached)) return cached;
            BitmapFont font = null;
            try
            {
                if (FontDir != null)
                {
                    string xml = Path.Combine(FontDir, name + ".xml");
                    string tex = Path.Combine(FontDir, name + ".nutexb");
                    if (File.Exists(xml) && File.Exists(tex))
                        font = LoadInner(name, xml, tex);
                }
            }
            catch
            {
                font = null;
            }
            _cache[name] = font;
            return font;
        }
    }

    private static BitmapFont LoadInner(string name, string xmlPath, string texPath)
    {
        var f = new BitmapFont { Name = name };
        string xml = File.ReadAllText(xmlPath);
        var head = Regex.Match(xml, "<font [^>]*fontSize=\"(\\d+)\"[^>]*fontPoint=\"(\\d+)\"");
        f.FontSizePx = head.Success ? int.Parse(head.Groups[1].Value) : 46;
        f.FontPoint = head.Success ? int.Parse(head.Groups[2].Value) : 32;
        foreach (Match m in Regex.Matches(xml,
            "<glyph index=\"(\\d+)\"[^>]*offsetU=\"(\\d+)\" offsetV=\"(\\d+)\" width=\"(\\d+)\" height=\"(\\d+)\""))
        {
            f._glyphs[int.Parse(m.Groups[1].Value)] = new Glyph
            {
                U = int.Parse(m.Groups[2].Value),
                V = int.Parse(m.Groups[3].Value),
                W = int.Parse(m.Groups[4].Value),
                H = int.Parse(m.Groups[5].Value),
            };
        }

        var tex = NutexbFile.Load(texPath);
        var pix = tex.DecodeLayerPixels(0);
        f._texW = tex.Width;
        f._texH = tex.Height;
        f._alpha = new byte[pix.Length];
        for (int i = 0; i < pix.Length; i++)
            f._alpha[i] = (byte)(pix[i] >> 24);
        return f;
    }

    public string DebugGlyphStats(char c)
    {
        if (!_glyphs.TryGetValue(c, out var g)) return $"'{c}': グリフ無し";
        int opaque = 0;
        int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
        for (int y = g.V; y < g.V + g.H; y++)
            for (int x = g.U; x < g.U + g.W; x++)
                if (_alpha[x + y * _texW] >= 32)
                {
                    if (_alpha[x + y * _texW] >= 200) opaque++;
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
        string ink = maxX < 0 ? "インク無し"
            : $"インク={maxX - minX + 1}x{maxY - minY + 1}@({minX - g.U},{minY - g.V})";
        return $"'{c}': {g.W}x{g.H} 不透明={opaque} {ink}";
    }

    public (float Top, float Bottom) InkSpan(string text)
    {
        float top = float.MaxValue, bot = float.MinValue;
        foreach (char c in text)
        {
            if (!_glyphs.TryGetValue(c, out var g)) continue;
            for (int y = g.V; y < g.V + g.H; y++)
            {
                bool any = false;
                for (int x = g.U; x < g.U + g.W && !any; x++)
                    any = _alpha[x + y * _texW] >= 32;
                if (!any) continue;
                top = Math.Min(top, y - g.V);
                bot = Math.Max(bot, y - g.V + 1);
            }
        }
        return top > bot ? (0, 0) : (top, bot);
    }

    public bool CoverageOk(string text)
    {
        int total = 0, ok = 0;
        foreach (char c in text)
        {
            if (c is ' ' or '\n' or '\r' or '　') continue;
            total++;
            if (_glyphs.ContainsKey(c)) ok++;
        }
        return total == 0 || ok * 2 >= total;
    }

    private float ScaleFor(float sizePx) => sizePx / FontPoint;

    private float Advance(int cp, float scale)
        => (_glyphs.TryGetValue(cp, out var g) ? g.W : FontSizePx * 0.5f) * scale;

    public float MeasureWidth(string text, float sizePx) => LineWidth(text, ScaleFor(sizePx));

    private float LineWidth(string line, float scale)
    {
        float w = 0;
        foreach (char c in line) w += Advance(c, scale);
        return w;
    }

    public uint[] RenderBox(string text, float sizePx, Color color, int align, int w, int h, float outlinePx = 0, float lineBoxPx = -1, int padBottom = 0, Color? edgeColor = null)
    {
        string key = $"{text}\x01{sizePx}\x01{color.ToArgb()}\x01{align}\x01{w}\x01{h}\x01{outlinePx}\x01{lineBoxPx}\x01{padBottom}\x01{edgeColor?.ToArgb() ?? 1}";
        lock (_boxLru)
        {
            if (_boxCache.TryGetValue(key, out var hit))
            {
                _boxLru.Remove(hit);
                _boxLru.AddFirst(hit);
                return hit.Value.Px;
            }
        }
        var result = RenderBoxUncached(text, sizePx, color, align, w, h, outlinePx, lineBoxPx, padBottom, edgeColor);
        lock (_boxLru)
        {
            if (!_boxCache.ContainsKey(key))
            {
                _boxCache[key] = _boxLru.AddFirst((key, result));
                _boxCacheBytes += result.Length * 4L;
                while (_boxCacheBytes > BoxCacheMaxBytes && _boxLru.Last != null)
                {
                    var old = _boxLru.Last;
                    _boxLru.RemoveLast();
                    _boxCache.Remove(old.Value.Key);
                    _boxCacheBytes -= old.Value.Px.Length * 4L;
                }
            }
        }
        return result;
    }

    private readonly Dictionary<string, LinkedListNode<(string Key, uint[] Px)>> _boxCache = new();
    private readonly LinkedList<(string Key, uint[] Px)> _boxLru = new();
    private long _boxCacheBytes;
    private const long BoxCacheMaxBytes = 48 << 20;

    private uint[] RenderBoxUncached(string text, float sizePx, Color color, int align, int w, int h, float outlinePx, float lineBoxPx, int padBottom, Color? edgeColor)
    {
        var lines = text.Replace("\r", "").Split('\n');
        float baseScale = ScaleFor(sizePx);
        float scale = baseScale;
        if (lines.Length == 1)
        {
            float tw = LineWidth(lines[0], scale) + (align == 0 ? Math.Max(0f, outlinePx) : 0f);
            if (tw > w) scale *= w / tw;
        }

        float radius = outlinePx * (scale / baseScale);

        int bh = h + Math.Max(0, padBottom);
        var cov = new byte[w * bh];
        float lineH = lineBoxPx > 0 ? lineBoxPx : FontSizePx * scale;
        float y = (h - lines.Length * lineH) / 2f;
        foreach (string line in lines)
        {
            float tw = LineWidth(line, scale);
            float x = align == 2 ? (w - tw) / 2f : align == 1 ? w - tw : radius;
            foreach (char c in line)
            {
                if (_glyphs.TryGetValue(c, out var g) && g.W > 0 && g.H > 0)
                    DrawGlyphAlpha(cov, w, bh, g, x, y, scale);
                x += Advance(c, scale);
            }
            y += lineH;
        }

        byte[] outline = radius > 0.05f ? Dilate(cov, w, bh, radius) : null;

        var edge = edgeColor ?? Color.Black;
        var buf = new uint[w * bh];
        for (int i = 0; i < buf.Length; i++)
        {
            int ta = cov[i];
            int oa = outline?[i] ?? 0;
            if (ta == 0 && oa == 0) continue;
            int ea = oa * (255 - ta) / 255;
            uint a = (uint)(ta + ea);
            uint r = (uint)((color.R * ta + edge.R * ea) / 255);
            uint g2 = (uint)((color.G * ta + edge.G * ea) / 255);
            uint b = (uint)((color.B * ta + edge.B * ea) / 255);
            buf[i] = (a << 24) | (r << 16) | (g2 << 8) | b;
        }
        return buf;
    }

    private static byte[] Dilate(byte[] cov, int w, int h, float radius)
    {
        int r = (int)MathF.Ceiling(radius);
        var outAlpha = new byte[cov.Length];
        int d = 2 * r + 1;
        var wgtTab = new int[d * d];
        for (int dy = -r; dy <= r; dy++)
            for (int dx = -r; dx <= r; dx++)
            {
                float dist = MathF.Sqrt(dx * dx + dy * dy);
                wgtTab[(dy + r) * d + (dx + r)] = (int)(Math.Clamp(radius + 1f - dist, 0f, 1f) * 256f);
            }
        var rowMin = new int[h];
        var rowMax = new int[h];
        for (int y = 0; y < h; y++)
        {
            int lo = int.MaxValue, hi = -1, rb = y * w;
            for (int x = 0; x < w; x++)
                if (cov[rb + x] != 0) { if (x < lo) lo = x; hi = x; }
            rowMin[y] = lo;
            rowMax[y] = hi;
        }
        System.Threading.Tasks.Parallel.For(0, h, y =>
        {
            int spanLo = int.MaxValue, spanHi = -1;
            for (int ny = Math.Max(0, y - r); ny <= Math.Min(h - 1, y + r); ny++)
            {
                if (rowMax[ny] < 0) continue;
                if (rowMin[ny] < spanLo) spanLo = rowMin[ny];
                if (rowMax[ny] > spanHi) spanHi = rowMax[ny];
            }
            if (spanHi < 0) return;
            int xs = Math.Max(0, spanLo - r), xe = Math.Min(w - 1, spanHi + r);
            int rowBase = y * w;
            for (int x = xs; x <= xe; x++)
            {
                if (cov[rowBase + x] == 255) { outAlpha[rowBase + x] = 255; continue; }
                int best = 0;
                for (int dy = -r; dy <= r && best < 255; dy++)
                {
                    int ny = y + dy;
                    if (ny < 0 || ny >= h || rowMax[ny] < 0) continue;
                    int nx0 = Math.Max(Math.Max(0, x - r), rowMin[ny]);
                    int nx1 = Math.Min(Math.Min(w - 1, x + r), rowMax[ny]);
                    int nb = ny * w;
                    int wb = (dy + r) * d + r - x;
                    for (int nx = nx0; nx <= nx1; nx++)
                    {
                        int a = cov[nb + nx];
                        if (a == 0) continue;
                        int v = a * wgtTab[wb + nx] >> 8;
                        if (v > best)
                        {
                            best = v;
                            if (best >= 255) break;
                        }
                    }
                }
                outAlpha[rowBase + x] = (byte)best;
            }
        });
        return outAlpha;
    }

    private void DrawGlyphAlpha(byte[] cov, int bw, int bh, Glyph g, float x, float y, float scale)
    {
        int dw = Math.Max(1, (int)MathF.Ceiling(g.W * scale));
        int dh = Math.Max(1, (int)MathF.Ceiling(g.H * scale));
        int x0 = (int)MathF.Floor(x), y0 = (int)MathF.Floor(y);
        for (int dy = 0; dy < dh; dy++)
        {
            int py = y0 + dy;
            if (py < 0 || py >= bh) continue;
            float sy = g.V + (dy + 0.5f) / scale - 0.5f;
            for (int dx = 0; dx < dw; dx++)
            {
                int px = x0 + dx;
                if (px < 0 || px >= bw) continue;
                float sx = g.U + (dx + 0.5f) / scale - 0.5f;
                int a = SampleBilinear(sx, sy, g);
                int i = px + py * bw;
                if (a > cov[i]) cov[i] = (byte)a;
            }
        }
    }

    private int SampleBilinear(float sx, float sy, Glyph g)
    {
        int ix = (int)MathF.Floor(sx), iy = (int)MathF.Floor(sy);
        float fx = sx - ix, fy = sy - iy;
        int A(int xx, int yy)
        {
            xx = Math.Clamp(xx, g.U, g.U + g.W - 1);
            yy = Math.Clamp(yy, g.V, g.V + g.H - 1);
            return _alpha[xx + yy * _texW];
        }
        float top = A(ix, iy) * (1 - fx) + A(ix + 1, iy) * fx;
        float bot = A(ix, iy + 1) * (1 - fx) + A(ix + 1, iy + 1) * fx;
        return (int)(top * (1 - fy) + bot * fy + 0.5f);
    }
}
