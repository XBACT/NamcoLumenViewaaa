using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using NamcoLumenViewaaa.Formats;

namespace NamcoLumenViewaaa.UI;

public enum BackdropMode { Checker, Black, Gray, White, Magenta }

public class RenderView : Panel
{
    public NulmPlayback Playback;
    public string ErrorText;

    public int AtlasIndex = -1;

    public BackdropMode Backdrop = BackdropMode.Checker;
    public bool ShowStageFrame = true;
    public bool NearestFilter = true;
    public bool ShowHelp;
    public bool MarkSlots = true;

    public float Zoom { get; private set; } = 1f;
    private PointF _origin;
    private bool _panning;
    private Point _panStart;
    private PointF _originStart;

    public event EventHandler ViewChanged;

    private uint[] _buf;
    private int _bufW, _bufH;
    private Bitmap _blit;
    private Bitmap _atlasBmp;
    private int _atlasBmpIndex = -1;
    private NulmPlayback _atlasBmpOwner;

    public RenderView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                 ControlStyles.Opaque | ControlStyles.Selectable |
                 ControlStyles.OptimizedDoubleBuffer, true);
        BackColor = Theme.Canvas;
        AllowDrop = true;
        TabStop = true;
        Cursor = Cursors.Default;
    }

    public void ResetAtlasCache()
    {
        _atlasBmp?.Dispose();
        _atlasBmp = null;
        _atlasBmpIndex = -1;
    }


    private RectangleF ContentRect =>
        AtlasIndex >= 0 && Playback != null && AtlasIndex < Playback.Atlases.Count
            ? new RectangleF(0, 0, Playback.Atlases[AtlasIndex].Width, Playback.Atlases[AtlasIndex].Height)
            : Playback?.ViewRect ?? new RectangleF(0, 0, 1920, 1080);

    public bool FitWholeView;

    public RectangleF FitTarget
    {
        get
        {
            if (Playback == null || AtlasIndex >= 0) return ContentRect;
            var vr = Playback.ViewRect;
            var stage = new RectangleF(0, 0, Math.Max(1f, Playback.Movie.Width), Math.Max(1f, Playback.Movie.Height));
            if (FitWholeView) return vr;
            return vr.Width * vr.Height > stage.Width * stage.Height * 1.3f ? stage : vr;
        }
    }

    public void FitToWindow()
    {
        var t = FitTarget;
        if (t.Width <= 0 || t.Height <= 0) return;
        float z = Math.Clamp(Math.Min(ClientSize.Width / t.Width, ClientSize.Height / t.Height) * 0.94f, 0.01f, 64f);
        var c = ContentRect;
        SetView(z, new PointF(
            ClientSize.Width / 2f - (t.X + t.Width / 2f - c.X) * z,
            ClientSize.Height / 2f - (t.Y + t.Height / 2f - c.Y) * z));
    }

    public void ResetZoom()
    {
        var t = FitTarget;
        var c = ContentRect;
        SetView(1f, new PointF(
            ClientSize.Width / 2f - (t.X + t.Width / 2f - c.X),
            ClientSize.Height / 2f - (t.Y + t.Height / 2f - c.Y)));
    }

    private void SetView(float zoom, PointF? origin)
    {
        Zoom = zoom;
        var c = ContentRect;
        _origin = origin ?? new PointF((ClientSize.Width - c.Width * zoom) / 2f,
                                       (ClientSize.Height - c.Height * zoom) / 2f);
        ViewChanged?.Invoke(this, EventArgs.Empty);
        Invalidate();
    }

    public PointF ToContent(Point screen)
    {
        var c = ContentRect;
        return new PointF(c.X + (screen.X - _origin.X) / Zoom, c.Y + (screen.Y - _origin.Y) / Zoom);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (Playback == null) return;
        var anchor = ToContent(e.Location);
        var c = ContentRect;
        float step = e.Delta > 0 ? 1.15f : 1f / 1.15f;
        if (ModifierKeys.HasFlag(Keys.Control)) step = e.Delta > 0 ? 1.03f : 1f / 1.03f;
        float z = Math.Clamp(Zoom * step, 0.02f, 64f);
        SetView(z, new PointF(e.X - (anchor.X - c.X) * z, e.Y - (anchor.Y - c.Y) * z));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        Focus();
        if (e.Button is MouseButtons.Left or MouseButtons.Middle)
        {
            _panning = true;
            _panStart = e.Location;
            _originStart = _origin;
            Cursor = Cursors.SizeAll;
        }
        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_panning)
            SetView(Zoom, new PointF(_originStart.X + (e.X - _panStart.X),
                                     _originStart.Y + (e.Y - _panStart.Y)));
        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (_panning) { _panning = false; Cursor = Cursors.Default; }
        base.OnMouseUp(e);
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        FitToWindow();
        base.OnMouseDoubleClick(e);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Invalidate();
    }


    private void EnsureBuffers(int w, int h)
    {
        if (_buf != null && _bufW == w && _bufH == h) return;
        _buf = new uint[w * h];
        _bufW = w; _bufH = h;
        _blit?.Dispose();
        _blit = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
    }

    private void FillBackdrop(uint[] buf, int w, int h)
    {
        if (Backdrop == BackdropMode.Checker)
        {
            const int cell = 8;
            uint a = 0xFF1E1E22, b = 0xFF26262B;
            for (int y = 0; y < h; y++)
            {
                bool row = ((y / cell) & 1) != 0;
                int o = y * w;
                for (int x = 0; x < w; x++)
                    buf[o + x] = (((x / cell) & 1) != 0) == row ? a : b;
            }
            return;
        }
        uint c = Backdrop switch
        {
            BackdropMode.Black => 0xFF000000,
            BackdropMode.Gray => 0xFF808080,
            BackdropMode.White => 0xFFFFFFFF,
            _ => 0xFFFF00FF,
        };
        buf.AsSpan(0, w * h).Fill(c);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        int w = ClientSize.Width, h = ClientSize.Height;
        if (w <= 0 || h <= 0) return;

        if (Playback == null)
        {
            DrawEmptyState(g, w, h);
            DrawHelp(g, w, h);
            return;
        }

        if (AtlasIndex >= 0)
        {
            DrawAtlas(g, w, h);
            string kind = AtlasIndex < Playback.Atlases.Count
                ? "   " + Lang.AtlasSourceLabel(Playback.Atlases[AtlasIndex].Source,
                                                Playback.Atlases[AtlasIndex].Layer)
                : "";
            DrawOverlayText(g, Lang.AtlasOverlay(AtlasIndex, kind, Zoom));
            DrawHelp(g, w, h);
            return;
        }

        EnsureBuffers(w, h);
        FillBackdrop(_buf, w, h);

        var vr = Playback.ViewRect;
        var m = new[] { Zoom, 0f, 0f, Zoom, _origin.X - vr.X * Zoom, _origin.Y - vr.Y * Zoom };
        Playback.MarkPlaceholders = MarkSlots;
        try { Playback.DrawRoot(_buf, w, h, m, 1f); }
        catch (Exception ex) { ErrorText = ex.Message; }

        Blit(g, w, h);
        DrawSlotMarkers(g);

        if (ShowStageFrame)
        {
            var mv = Playback.Movie;
            float sx = _origin.X + (0 - vr.X) * Zoom;
            float sy = _origin.Y + (0 - vr.Y) * Zoom;
            using var pen = new Pen(Color.FromArgb(150, 240, 122, 42)) { DashStyle = DashStyle.Dash };
            g.DrawRectangle(pen, sx, sy, mv.Width * Zoom, mv.Height * Zoom);
        }

        var stageRect = new RectangleF(0, 0, Playback.Movie.Width, Playback.Movie.Height);
        bool expanded = vr.Width * vr.Height > stageRect.Width * stageRect.Height * 1.3f;
        DrawOverlayText(g, expanded
            ? Lang.FitOverlay(Zoom, FitWholeView)
            : $"{Zoom * 100:0}%");
        DrawHelp(g, w, h);
    }

    private void DrawSlotMarkers(Graphics g)
    {
        var list = Playback?.Placeholders;
        if (list == null || list.Count == 0) return;

        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var fill = new SolidBrush(Color.FromArgb(14, 240, 122, 42));
        using var pen = new Pen(Color.FromArgb(150, 240, 122, 42), 1.4f) { DashStyle = DashStyle.Dash };
        using var corner = new Pen(Color.FromArgb(225, 240, 122, 42), 2.5f);

        foreach (var (ch, name, quad) in list)
        {
            float minX = quad.Min(p => p.X), maxX = quad.Max(p => p.X);
            float minY = quad.Min(p => p.Y), maxY = quad.Max(p => p.Y);
            if (maxX < 0 || maxY < 0 || minX > ClientSize.Width || minY > ClientSize.Height) continue;
            if (maxX - minX < 8 || maxY - minY < 8) continue;

            g.FillPolygon(fill, quad);
            g.DrawPolygon(pen, quad);
            float len = Math.Min(26f, Math.Min(maxX - minX, maxY - minY) / 4f);
            for (int i = 0; i < 4; i++)
            {
                var p0 = quad[i];
                g.DrawLine(corner, p0, Lerp(p0, quad[(i + 1) % 4], len));
                g.DrawLine(corner, p0, Lerp(p0, quad[(i + 3) % 4], len));
            }

            string label = name != null ? $"{name}  ch{ch}" : Lang.SlotLabel(ch);
            var size = TextRenderer.MeasureText(g, label, Theme.UiFontSmall);
            int boxW = size.Width + 14, boxH = size.Height + 8;
            if (maxX - minX < boxW + 12 || maxY - minY < boxH + 12) continue;

            var box = new Rectangle((int)Math.Max(minX + 6, 2), (int)Math.Max(minY + 6, 2), boxW, boxH);
            Theme.Fill(g, box, Color.FromArgb(225, 24, 24, 27));
            Theme.Outline(g, box, Color.FromArgb(170, 240, 122, 42));
            TextRenderer.DrawText(g, label, Theme.UiFontSmall, box, Theme.Accent,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    private static PointF Lerp(PointF a, PointF b, float dist)
    {
        float dx = b.X - a.X, dy = b.Y - a.Y;
        float len = MathF.Sqrt(dx * dx + dy * dy);
        if (len < 0.001f) return a;
        float t = Math.Min(1f, dist / len);
        return new PointF(a.X + dx * t, a.Y + dy * t);
    }

    private void DrawOverlayText(Graphics g, string text)
    {
        var size = TextRenderer.MeasureText(g, text, Theme.UiFontSmall);
        var box = new Rectangle(10, ClientSize.Height - size.Height - 16, size.Width + 16, size.Height + 8);
        Theme.Fill(g, box, Color.FromArgb(150, 0, 0, 0));
        TextRenderer.DrawText(g, text, Theme.UiFontSmall, box, Theme.Text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }

    private void DrawHelp(Graphics g, int w, int h)
    {
        if (!ShowHelp) return;
        var helpKeys = Lang.HelpKeys;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var dim = new SolidBrush(Color.FromArgb(190, 10, 10, 12)))
            g.FillRectangle(dim, 0, 0, w, h);

        int rowH = Font.Height + 6, padTop = Font.Height * 3;
        int boxW = Math.Min(600, w - 40);
        int boxH = Math.Min(h - 40, padTop + helpKeys.Length * rowH + 18);
        var box = new Rectangle((w - boxW) / 2, (h - boxH) / 2, boxW, boxH);
        Theme.Fill(g, box, Color.FromArgb(240, 32, 32, 36));
        Theme.Outline(g, box, Theme.Line);

        using var head = new Font("Yu Gothic UI", 12f, FontStyle.Bold);
        TextRenderer.DrawText(g, Lang.HelpTitle, head, new Rectangle(box.X + 24, box.Y + 18, box.Width - 48, 26),
            Theme.Accent, TextFormatFlags.Left | TextFormatFlags.NoPrefix);

        int y = box.Y + padTop;
        foreach (var (key, desc) in helpKeys)
        {
            if (y + rowH > box.Bottom - 8) break;
            TextRenderer.DrawText(g, key, Theme.UiFontSmall, new Rectangle(box.X + 24, y, 168, rowH),
                Theme.Accent, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, desc, Theme.UiFontSmall,
                new Rectangle(box.X + 200, y, box.Width - 224, rowH), Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            y += rowH;
        }
    }

    private void Blit(Graphics g, int w, int h)
    {
        var bd = _blit.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try
        {
            var asInt = System.Runtime.CompilerServices.Unsafe.As<int[]>(_buf);
            if (bd.Stride == w * 4)
                Marshal.Copy(asInt, 0, bd.Scan0, w * h);
            else
                for (int y = 0; y < h; y++)
                    Marshal.Copy(asInt, y * w, bd.Scan0 + y * bd.Stride, w);
        }
        finally { _blit.UnlockBits(bd); }
        g.CompositingMode = CompositingMode.SourceCopy;
        g.DrawImageUnscaled(_blit, 0, 0);
        g.CompositingMode = CompositingMode.SourceOver;
    }

    private void DrawAtlas(Graphics g, int w, int h)
    {
        EnsureBuffers(w, h);
        FillBackdrop(_buf, w, h);
        Blit(g, w, h);

        if (AtlasIndex >= Playback.Atlases.Count) return;
        if (_atlasBmp == null || _atlasBmpIndex != AtlasIndex || _atlasBmpOwner != Playback)
        {
            _atlasBmp?.Dispose();
            var a = Playback.Atlases[AtlasIndex];
            var px = (uint[])a.Pixels.Clone();
            _atlasBmp = MakePArgb(px, a.Width, a.Height);
            _atlasBmpIndex = AtlasIndex;
            _atlasBmpOwner = Playback;
        }
        g.InterpolationMode = NearestFilter && Zoom >= 1f
            ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBilinear;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(_atlasBmp, _origin.X, _origin.Y, _atlasBmp.Width * Zoom, _atlasBmp.Height * Zoom);
        using var pen = new Pen(Color.FromArgb(70, 255, 255, 255));
        g.DrawRectangle(pen, _origin.X, _origin.Y, _atlasBmp.Width * Zoom, _atlasBmp.Height * Zoom);
    }

    private static Bitmap MakePArgb(uint[] px, int w, int h)
    {
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        var bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try
        {
            var asInt = System.Runtime.CompilerServices.Unsafe.As<int[]>(px);
            for (int y = 0; y < h; y++)
                Marshal.Copy(asInt, y * w, bd.Scan0 + y * bd.Stride, w);
        }
        finally { bmp.UnlockBits(bd); }
        return bmp;
    }

    private void DrawEmptyState(Graphics g, int w, int h)
    {
        g.Clear(Theme.Canvas);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        if (ErrorText != null)
        {
            using var errFont = new Font("Yu Gothic UI", 10f);
            var box = new Rectangle(w / 2 - 320, h / 2 - 60, 640, 120);
            TextRenderer.DrawText(g, Lang.LoadFailed + "\n\n" + ErrorText, errFont, box,
                Color.FromArgb(230, 120, 110),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            return;
        }

        var r = new Rectangle(w / 2 - 230, h / 2 - 90, 460, 180);
        if (r.Width > 40 && r.Height > 40)
        {
            using var pen = new Pen(Color.FromArgb(70, 255, 255, 255), 2f) { DashStyle = DashStyle.Dash };
            g.DrawRectangle(pen, r);
        }
        using var big = new Font("Yu Gothic UI", 13f, FontStyle.Bold);
        using var small = new Font("Yu Gothic UI", 9f);
        TextRenderer.DrawText(g, Lang.DropHereBig, big,
            new Rectangle(r.X, r.Y + 46, r.Width, 30), Theme.Text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, Lang.DropHereSmall,
            small, new Rectangle(r.X, r.Y + 82, r.Width, 50), Theme.TextDim,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _blit?.Dispose();
            _atlasBmp?.Dispose();
        }
        base.Dispose(disposing);
    }
}
