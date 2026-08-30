using System;
using System.Threading.Tasks;

namespace NamcoLumenViewaaa.Formats;

internal sealed class SoftRaster
{
    private struct Cmd
    {
        public AtlasImage Atlas;
        public float X0, Y0, U0, V0, X1, Y1, U1, V1, X2, Y2, U2, V2;
        public float InvArea;
        public int MinX, MaxX, MinY, MaxY;
        public int MrFix, MgFix, MbFix;
        public int ArI, AgI, AbI;
        public int SrcAlphaMul;
        public bool PlainColor;
        public bool Additive;
        public bool Solid;
        public uint SolidColor;
        public float[] ClipEdges;
        public float UClampLo, UClampHi, VClampLo, VClampHi;
        public bool Wrap;
    }

    private uint[] _buf;
    private int _w, _h;
    private bool _clear;
    private Cmd[] _cmds = new Cmd[512];
    private int _count;

    public struct ClipRegion
    {
        public float X0, Y0, X1, Y1;
        public float[] Edges;
    }

    public ClipRegion? Scissor;

    public void Begin(uint[] buf, int w, int h, bool clear)
    {
        _buf = buf;
        _w = w;
        _h = h;
        _clear = clear;
        _count = 0;
        Scissor = null;
    }

    public void Push(AtlasImage atlas,
        float x0, float y0, float u0, float v0,
        float x1, float y1, float u1, float v1,
        float x2, float y2, float u2, float v2,
        float mr, float mg, float mb, float ar, float ag, float ab,
        float alpha, bool plainColor, bool additive = false, bool wrap = false)
    {
        float area = (x1 - x0) * (y2 - y0) - (x2 - x0) * (y1 - y0);
        if (area == 0) return;
        if (area < 0)
        {
            (x1, y1, u1, v1, x2, y2, u2, v2) = (x2, y2, u2, v2, x1, y1, u1, v1);
            area = -area;
        }

        int minX = Math.Max(0, (int)MathF.Floor(MathF.Min(x0, MathF.Min(x1, x2))));
        int maxX = Math.Min(_w - 1, (int)MathF.Ceiling(MathF.Max(x0, MathF.Max(x1, x2))));
        int minY = Math.Max(0, (int)MathF.Floor(MathF.Min(y0, MathF.Min(y1, y2))));
        int maxY = Math.Min(_h - 1, (int)MathF.Ceiling(MathF.Max(y0, MathF.Max(y1, y2))));
        float[] clipEdges = null;
        if (Scissor is { } sc)
        {
            minX = Math.Max(minX, (int)MathF.Floor(sc.X0));
            maxX = Math.Min(maxX, (int)MathF.Ceiling(sc.X1));
            minY = Math.Max(minY, (int)MathF.Floor(sc.Y0));
            maxY = Math.Min(maxY, (int)MathF.Ceiling(sc.Y1));
            clipEdges = sc.Edges;
        }
        if (minX > maxX || minY > maxY) return;

        int alphaMul = (int)(Math.Clamp(alpha, 0f, 1f) * 256f + 0.5f);
        if (alphaMul == 0) return;

        if (_count == _cmds.Length)
            Array.Resize(ref _cmds, _cmds.Length * 2);
        ref var c = ref _cmds[_count++];
        c.Atlas = atlas;
        c.X0 = x0; c.Y0 = y0; c.U0 = u0; c.V0 = v0;
        c.X1 = x1; c.Y1 = y1; c.U1 = u1; c.V1 = v1;
        c.X2 = x2; c.Y2 = y2; c.U2 = u2; c.V2 = v2;
        c.InvArea = 1f / area;
        c.MinX = minX; c.MaxX = maxX; c.MinY = minY; c.MaxY = maxY;
        c.MrFix = (int)(mr * 256f + 0.5f);
        c.MgFix = (int)(mg * 256f + 0.5f);
        c.MbFix = (int)(mb * 256f + 0.5f);
        c.ArI = (int)MathF.Round(ar);
        c.AgI = (int)MathF.Round(ag);
        c.AbI = (int)MathF.Round(ab);
        c.SrcAlphaMul = alphaMul;
        c.PlainColor = plainColor;
        c.Additive = additive;
        c.ClipEdges = clipEdges;
        c.Wrap = wrap && (atlas.Width > 1 || atlas.Height > 1);

        float uMin = MathF.Min(u0, MathF.Min(u1, u2)), uMax = MathF.Max(u0, MathF.Max(u1, u2));
        float vMin = MathF.Min(v0, MathF.Min(v1, v2)), vMax = MathF.Max(v0, MathF.Max(v1, v2));
        c.UClampLo = uMin + 0.5f; c.UClampHi = uMax - 0.5f;
        if (c.UClampHi < c.UClampLo) c.UClampLo = c.UClampHi = (uMin + uMax) * 0.5f;
        c.VClampLo = vMin + 0.5f; c.VClampHi = vMax - 0.5f;
        if (c.VClampHi < c.VClampLo) c.VClampLo = c.VClampHi = (vMin + vMax) * 0.5f;

        c.Solid = atlas.Width == 1 && atlas.Height == 1;
        if (c.Solid)
        {
            uint s = ComposeSource(atlas.Pixels[0], ref c);
            if (s >> 24 == 0) { _count--; return; }
            c.SolidColor = s;
        }
    }

    private static uint ComposeSource(uint s, ref Cmd c)
    {
        int sa = (int)(s >> 24);
        if (sa == 0) return 0;
        int sr = (int)(s >> 16) & 255, sg = (int)(s >> 8) & 255, sb = (int)s & 255;
        if (c.SrcAlphaMul < 256)
        {
            sa = sa * c.SrcAlphaMul >> 8;
            if (sa == 0) return 0;
            sr = sr * c.SrcAlphaMul >> 8;
            sg = sg * c.SrcAlphaMul >> 8;
            sb = sb * c.SrcAlphaMul >> 8;
        }
        if (!c.PlainColor)
        {
            sr = Math.Clamp((sr * c.MrFix >> 8) + (c.ArI * sa * 257 >> 16), 0, sa);
            sg = Math.Clamp((sg * c.MgFix >> 8) + (c.AgI * sa * 257 >> 16), 0, sa);
            sb = Math.Clamp((sb * c.MbFix >> 8) + (c.AbI * sa * 257 >> 16), 0, sa);
        }
        return ((uint)sa << 24) | ((uint)sr << 16) | ((uint)sg << 8) | (uint)sb;
    }

    public void Flush()
    {
        var buf = _buf;
        if (buf == null) return;
        int bands = Math.Clamp(_h / 16, 1, Environment.ProcessorCount * 2);
        if (bands <= 1 || _count == 0)
        {
            RunBand(0, _h - 1);
        }
        else
        {
            int rowsPer = (_h + bands - 1) / bands;
            Parallel.For(0, bands, b =>
                RunBand(b * rowsPer, Math.Min(_h - 1, b * rowsPer + rowsPer - 1)));
        }
        _count = 0;
        _buf = null;
    }

    private void RunBand(int yStart, int yEnd)
    {
        if (yStart > yEnd) return;
        if (_clear)
            Array.Clear(_buf, yStart * _w, (yEnd - yStart + 1) * _w);
        for (int i = 0; i < _count; i++)
        {
            ref var c = ref _cmds[i];
            int y0 = Math.Max(c.MinY, yStart), y1 = Math.Min(c.MaxY, yEnd);
            if (y0 > y1) continue;
            if (c.Solid) RasterRowsSolid(ref c, y0, y1);
            else RasterRows(ref c, y0, y1);
        }
    }

    private static void RowSpan(float e0, float d0, float e1, float d1, float e2, float d2,
                               int width, out int iLo, out int iHi)
    {
        iLo = 0;
        iHi = width;
        float cap = width + 1;
        if (d0 > 0) { int lo = (int)MathF.Ceiling(Math.Clamp(-e0 / d0, -1f, cap)); if (lo > iLo) iLo = lo; }
        else if (d0 < 0) { int hi = (int)MathF.Floor(Math.Clamp(-e0 / d0, -1f, cap)); if (hi < iHi) iHi = hi; }
        else if (e0 < 0) { iLo = 1; iHi = 0; return; }
        if (d1 > 0) { int lo = (int)MathF.Ceiling(Math.Clamp(-e1 / d1, -1f, cap)); if (lo > iLo) iLo = lo; }
        else if (d1 < 0) { int hi = (int)MathF.Floor(Math.Clamp(-e1 / d1, -1f, cap)); if (hi < iHi) iHi = hi; }
        else if (e1 < 0) { iLo = 1; iHi = 0; return; }
        if (d2 > 0) { int lo = (int)MathF.Ceiling(Math.Clamp(-e2 / d2, -1f, cap)); if (lo > iLo) iLo = lo; }
        else if (d2 < 0) { int hi = (int)MathF.Floor(Math.Clamp(-e2 / d2, -1f, cap)); if (hi < iHi) iHi = hi; }
        else if (e2 < 0) { iLo = 1; iHi = 0; }
    }

    private static void ApplyClipEdges(float[] eds, float px0, float py, int width,
                                       ref int iLo, ref int iHi)
    {
        float cap = width + 1;
        for (int k = 0; k < eds.Length; k += 3)
        {
            float a = eds[k];
            float e = a * px0 + eds[k + 1] * py + eds[k + 2];
            if (a > 0) { int lo = (int)MathF.Ceiling(Math.Clamp(-e / a, -1f, cap)); if (lo > iLo) iLo = lo; }
            else if (a < 0) { int hi = (int)MathF.Floor(Math.Clamp(-e / a, -1f, cap)); if (hi < iHi) iHi = hi; }
            else if (e < 0) { iLo = 1; iHi = 0; return; }
        }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static void Compose(ref uint dp, uint s, int srcAlphaMul,
        bool plainColor, int mrFix, int mgFix, int mbFix, int arI, int agI, int abI, bool additive)
    {
        int sa = (int)(s >> 24);
        if (sa == 0) return;
        int sr = (int)(s >> 16) & 255, sg = (int)(s >> 8) & 255, sb = (int)s & 255;
        if (srcAlphaMul < 256)
        {
            sa = sa * srcAlphaMul >> 8;
            if (sa == 0) return;
            sr = sr * srcAlphaMul >> 8;
            sg = sg * srcAlphaMul >> 8;
            sb = sb * srcAlphaMul >> 8;
        }
        if (!plainColor)
        {
            sr = Math.Clamp((sr * mrFix >> 8) + (arI * sa * 257 >> 16), 0, sa);
            sg = Math.Clamp((sg * mgFix >> 8) + (agI * sa * 257 >> 16), 0, sa);
            sb = Math.Clamp((sb * mbFix >> 8) + (abI * sa * 257 >> 16), 0, sa);
        }
        if (additive)
        {
            uint dc = dp;
            dp = ((uint)Math.Min(255, (int)(dc >> 24) + sa) << 24)
               | ((uint)Math.Min(255, (int)((dc >> 16) & 255) + sr) << 16)
               | ((uint)Math.Min(255, (int)((dc >> 8) & 255) + sg) << 8)
               | (uint)Math.Min(255, (int)(dc & 255) + sb);
            return;
        }
        if (sa >= 255)
        {
            dp = 0xFF000000u | (uint)(sr << 16) | (uint)(sg << 8) | (uint)sb;
            return;
        }
        uint dcol = dp;
        int inv = 255 - sa;
        int oa = sa + (int)(dcol >> 24) * inv / 255;
        int or_ = sr + ((int)(dcol >> 16) & 255) * inv / 255;
        int og = sg + ((int)(dcol >> 8) & 255) * inv / 255;
        int ob = sb + ((int)dcol & 255) * inv / 255;
        dp = ((uint)oa << 24) | ((uint)or_ << 16) | ((uint)og << 8) | (uint)ob;
    }

    private void RasterRows(ref Cmd c, int yStart, int yEnd)
    {
        var buf = _buf;
        int bw = _w;
        var atlas = c.Atlas;
        var tp = atlas.Pixels;
        int tw = atlas.Width, th = atlas.Height;
        float x0 = c.X0, y0f = c.Y0, x1 = c.X1, y1f = c.Y1, x2 = c.X2, y2f = c.Y2;
        float e0dx = y1f - y2f, e1dx = y2f - y0f, e2dx = y0f - y1f;
        float invArea = c.InvArea;
        int minX = c.MinX, maxX = c.MaxX;
        int srcAlphaMul = c.SrcAlphaMul;
        int mrFix = c.MrFix, mgFix = c.MgFix, mbFix = c.MbFix;
        int arI = c.ArI, agI = c.AgI, abI = c.AbI;
        bool plainColor = c.PlainColor, additive = c.Additive;
        float u0 = c.U0, v0 = c.V0, u1 = c.U1, v1 = c.V1, u2 = c.U2, v2 = c.V2;
        float dudx = (e0dx * u0 + e1dx * u1 + e2dx * u2) * invArea;
        float dvdx = (e0dx * v0 + e1dx * v1 + e2dx * v2) * invArea;
        float uLo = c.UClampLo, uHi = c.UClampHi, vLo = c.VClampLo, vHi = c.VClampHi;
        bool wrap = c.Wrap;
        bool axis = dvdx == 0f && tw > 1 && !wrap && Environment.GetEnvironmentVariable("NIJI_NO_AXIS") == null;
        long uLoFix = Math.Max(0L, (long)((uLo - 0.5f) * 65536f));
        long uHiFix = Math.Min(((long)(tw - 1) << 16) - 1, (long)((uHi - 0.5f) * 65536f));
        if (uHiFix < uLoFix) uHiFix = uLoFix;

        for (int y = yStart; y <= yEnd; y++)
        {
            float py = y + 0.5f;
            float px = minX + 0.5f;
            float e0 = (x2 - x1) * (py - y1f) - (y2f - y1f) * (px - x1);
            float e1 = (x0 - x2) * (py - y2f) - (y0f - y2f) * (px - x2);
            float e2 = (x1 - x0) * (py - y0f) - (y1f - y0f) * (px - x0);
            RowSpan(e0, e0dx, e1, e1dx, e2, e2dx, maxX - minX, out int iLo, out int iHi);
            if (iLo > iHi) continue;
            if (c.ClipEdges != null)
            {
                ApplyClipEdges(c.ClipEdges, px, py, maxX - minX, ref iLo, ref iHi);
                if (iLo > iHi) continue;
            }
            float u = ((e0 + e0dx * iLo) * u0 + (e1 + e1dx * iLo) * u1 + (e2 + e2dx * iLo) * u2) * invArea;
            float v = ((e0 + e0dx * iLo) * v0 + (e1 + e1dx * iLo) * v1 + (e2 + e2dx * iLo) * v2) * invArea;
            int rowBase = y * bw;
            int xs = minX + iLo, xe = minX + iHi;

            if (axis)
            {
                float vc = v < vLo ? vLo : (v > vHi ? vHi : v);
                float vy = vc - 0.5f;
                int ty = (int)MathF.Floor(vy);
                int fy = (int)((vy - ty) * 256f);
                int r0 = Math.Clamp(ty, 0, th - 1) * tw;
                int r1 = Math.Clamp(ty + 1, 0, th - 1) * tw;
                long ufix = (long)((u - 0.5f) * 65536f);
                long ustep = (long)(dudx * 65536f);
                for (int x = xs; x <= xe; x++, ufix += ustep)
                {
                    long uf = ufix;
                    if (uf < uLoFix) uf = uLoFix;
                    else if (uf > uHiFix) uf = uHiFix;
                    int xi = (int)(uf >> 16);
                    int fx = (int)(uf >> 8) & 255;
                    uint c00 = tp[r0 + xi], c10 = tp[r0 + xi + 1];
                    uint c01 = tp[r1 + xi], c11 = tp[r1 + xi + 1];
                    uint agT = (((c00 >> 8) & 0x00FF00FF) * (uint)(256 - fx) + ((c10 >> 8) & 0x00FF00FF) * (uint)fx) >> 8 & 0x00FF00FF;
                    uint agB = (((c01 >> 8) & 0x00FF00FF) * (uint)(256 - fx) + ((c11 >> 8) & 0x00FF00FF) * (uint)fx) >> 8 & 0x00FF00FF;
                    uint rbT = ((c00 & 0x00FF00FF) * (uint)(256 - fx) + (c10 & 0x00FF00FF) * (uint)fx) >> 8 & 0x00FF00FF;
                    uint rbB = ((c01 & 0x00FF00FF) * (uint)(256 - fx) + (c11 & 0x00FF00FF) * (uint)fx) >> 8 & 0x00FF00FF;
                    uint ag = (agT * (uint)(256 - fy) + agB * (uint)fy) >> 8 & 0x00FF00FF;
                    uint rb = (rbT * (uint)(256 - fy) + rbB * (uint)fy) >> 8 & 0x00FF00FF;
                    Compose(ref buf[rowBase + x], (ag << 8) | rb, srcAlphaMul,
                            plainColor, mrFix, mgFix, mbFix, arI, agI, abI, additive);
                }
                continue;
            }

            if (wrap)
            {
                for (int x = xs; x <= xe; x++, u += dudx, v += dvdx)
                {
                    uint s = SampleBilinearWrap(atlas, u, v);
                    Compose(ref buf[rowBase + x], s, srcAlphaMul,
                            plainColor, mrFix, mgFix, mbFix, arI, agI, abI, additive);
                }
                continue;
            }

            for (int x = xs; x <= xe; x++, u += dudx, v += dvdx)
            {
                float uu = u < uLo ? uLo : (u > uHi ? uHi : u);
                float vv = v < vLo ? vLo : (v > vHi ? vHi : v);
                uint s = SampleBilinear(atlas, uu, vv);
                Compose(ref buf[rowBase + x], s, srcAlphaMul,
                        plainColor, mrFix, mgFix, mbFix, arI, agI, abI, additive);
            }
        }
    }

    private void RasterRowsSolid(ref Cmd c, int yStart, int yEnd)
    {
        var buf = _buf;
        int bw = _w;
        float x0 = c.X0, y0f = c.Y0, x1 = c.X1, y1f = c.Y1, x2 = c.X2, y2f = c.Y2;
        float e0dx = y1f - y2f, e1dx = y2f - y0f, e2dx = y0f - y1f;
        int minX = c.MinX, maxX = c.MaxX;
        uint s = c.SolidColor;
        int sa = (int)(s >> 24);
        int sr = (int)(s >> 16) & 255, sg = (int)(s >> 8) & 255, sb = (int)s & 255;
        bool additive = c.Additive;
        bool opaque = !additive && sa >= 255;
        uint fill = 0xFF000000u | (uint)(sr << 16) | (uint)(sg << 8) | (uint)sb;
        int inv = 255 - sa;

        for (int y = yStart; y <= yEnd; y++)
        {
            float py = y + 0.5f;
            float px = minX + 0.5f;
            float e0 = (x2 - x1) * (py - y1f) - (y2f - y1f) * (px - x1);
            float e1 = (x0 - x2) * (py - y2f) - (y0f - y2f) * (px - x2);
            float e2 = (x1 - x0) * (py - y0f) - (y1f - y0f) * (px - x0);
            RowSpan(e0, e0dx, e1, e1dx, e2, e2dx, maxX - minX, out int iLo, out int iHi);
            if (iLo > iHi) continue;
            if (c.ClipEdges != null)
            {
                ApplyClipEdges(c.ClipEdges, px, py, maxX - minX, ref iLo, ref iHi);
                if (iLo > iHi) continue;
            }
            int rowBase = y * bw;
            int xs = minX + iLo, xe = minX + iHi;
            if (opaque)
            {
                Array.Fill(buf, fill, rowBase + xs, xe - xs + 1);
                continue;
            }
            for (int x = xs; x <= xe; x++)
            {
                ref uint dp = ref buf[rowBase + x];
                uint dc = dp;
                if (additive)
                {
                    dp = ((uint)Math.Min(255, (int)(dc >> 24) + sa) << 24)
                       | ((uint)Math.Min(255, (int)((dc >> 16) & 255) + sr) << 16)
                       | ((uint)Math.Min(255, (int)((dc >> 8) & 255) + sg) << 8)
                       | (uint)Math.Min(255, (int)(dc & 255) + sb);
                    continue;
                }
                int oa = sa + (int)(dc >> 24) * inv / 255;
                int or_ = sr + ((int)(dc >> 16) & 255) * inv / 255;
                int og = sg + ((int)(dc >> 8) & 255) * inv / 255;
                int ob = sb + ((int)dc & 255) * inv / 255;
                dp = ((uint)oa << 24) | ((uint)or_ << 16) | ((uint)og << 8) | (uint)ob;
            }
        }
    }

    private static uint SampleBilinearWrap(AtlasImage t, float u, float v)
    {
        int w = t.Width, h = t.Height;
        u -= 0.5f; v -= 0.5f;
        int x = (int)MathF.Floor(u), y = (int)MathF.Floor(v);
        int fx = (int)((u - x) * 256f), fy = (int)((v - y) * 256f);
        int x0 = ((x % w) + w) % w, x1 = (x0 + 1) % w;
        int y0 = ((y % h) + h) % h, y1 = (y0 + 1) % h;
        var p = t.Pixels;
        uint c00 = p[y0 * w + x0], c10 = p[y0 * w + x1];
        uint c01 = p[y1 * w + x0], c11 = p[y1 * w + x1];

        uint agT = ((((c00 >> 8) & 0x00FF00FF) * (uint)(256 - fx) + ((c10 >> 8) & 0x00FF00FF) * (uint)fx) >> 8) & 0x00FF00FF;
        uint agB = ((((c01 >> 8) & 0x00FF00FF) * (uint)(256 - fx) + ((c11 >> 8) & 0x00FF00FF) * (uint)fx) >> 8) & 0x00FF00FF;
        uint rbT = (((c00 & 0x00FF00FF) * (uint)(256 - fx) + (c10 & 0x00FF00FF) * (uint)fx) >> 8) & 0x00FF00FF;
        uint rbB = (((c01 & 0x00FF00FF) * (uint)(256 - fx) + (c11 & 0x00FF00FF) * (uint)fx) >> 8) & 0x00FF00FF;

        uint ag = ((agT * (uint)(256 - fy) + agB * (uint)fy) >> 8) & 0x00FF00FF;
        uint rb = ((rbT * (uint)(256 - fy) + rbB * (uint)fy) >> 8) & 0x00FF00FF;
        return (ag << 8) | rb;
    }

    private static uint SampleBilinear(AtlasImage t, float u, float v)
    {
        u -= 0.5f; v -= 0.5f;
        int x = (int)MathF.Floor(u), y = (int)MathF.Floor(v);
        int fx = (int)((u - x) * 256f), fy = (int)((v - y) * 256f);
        int w1 = t.Width - 1, h1 = t.Height - 1;
        int x0 = Math.Clamp(x, 0, w1), x1 = Math.Clamp(x + 1, 0, w1);
        int y0 = Math.Clamp(y, 0, h1), y1 = Math.Clamp(y + 1, 0, h1);
        var p = t.Pixels;
        uint c00 = p[y0 * t.Width + x0], c10 = p[y0 * t.Width + x1];
        uint c01 = p[y1 * t.Width + x0], c11 = p[y1 * t.Width + x1];

        uint ag00 = (c00 >> 8) & 0x00FF00FF, ag10 = (c10 >> 8) & 0x00FF00FF;
        uint ag01 = (c01 >> 8) & 0x00FF00FF, ag11 = (c11 >> 8) & 0x00FF00FF;
        uint rb00 = c00 & 0x00FF00FF, rb10 = c10 & 0x00FF00FF;
        uint rb01 = c01 & 0x00FF00FF, rb11 = c11 & 0x00FF00FF;

        uint agT = (ag00 * (uint)(256 - fx) + ag10 * (uint)fx) >> 8 & 0x00FF00FF;
        uint agB = (ag01 * (uint)(256 - fx) + ag11 * (uint)fx) >> 8 & 0x00FF00FF;
        uint rbT = (rb00 * (uint)(256 - fx) + rb10 * (uint)fx) >> 8 & 0x00FF00FF;
        uint rbB = (rb01 * (uint)(256 - fx) + rb11 * (uint)fx) >> 8 & 0x00FF00FF;

        uint ag = (agT * (uint)(256 - fy) + agB * (uint)fy) >> 8 & 0x00FF00FF;
        uint rb = (rbT * (uint)(256 - fy) + rbB * (uint)fy) >> 8 & 0x00FF00FF;
        return (ag << 8) | rb;
    }
}
