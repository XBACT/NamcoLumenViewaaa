using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace NamcoLumenViewaaa.UI;

public static class Theme
{
    public static readonly Color Bg = Color.FromArgb(24, 24, 27);
    public static readonly Color Panel = Color.FromArgb(32, 32, 36);
    public static readonly Color PanelAlt = Color.FromArgb(40, 40, 45);
    public static readonly Color Hover = Color.FromArgb(52, 52, 58);
    public static readonly Color Line = Color.FromArgb(58, 58, 64);
    public static readonly Color Canvas = Color.FromArgb(18, 18, 20);
    public static readonly Color Text = Color.FromArgb(226, 226, 230);
    public static readonly Color TextDim = Color.FromArgb(140, 140, 148);
    public static readonly Color Accent = Color.FromArgb(240, 122, 42);
    public static readonly Color AccentDim = Color.FromArgb(120, 62, 24);
    public static readonly Color Good = Color.FromArgb(96, 186, 128);

    public static readonly Font UiFont = new("Yu Gothic UI", 9f);
    public static readonly Font UiFontBold = new("Yu Gothic UI", 9f, FontStyle.Bold);
    public static readonly Font UiFontSmall = new("Yu Gothic UI", 8.25f);
    public static readonly Font MonoFont = new("Consolas", 8.5f);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    public static void DarkTitleBar(Form form)
    {
        try
        {
            int on = 1;
            if (DwmSetWindowAttribute(form.Handle, 20, ref on, sizeof(int)) != 0)
                DwmSetWindowAttribute(form.Handle, 19, ref on, sizeof(int));
        }
        catch {  }
    }

    public static void Fill(Graphics g, Rectangle r, Color color)
    {
        using var brush = new SolidBrush(color);
        g.FillRectangle(brush, r);
    }

    public static void Outline(Graphics g, Rectangle r, Color color, float width = 1f)
    {
        using var pen = new Pen(color, width);
        g.DrawRectangle(pen, r.X, r.Y, r.Width - 1, r.Height - 1);
    }
}

public class DarkLabel : Control
{
    public ContentAlignment Align = ContentAlignment.MiddleCenter;

    public DarkLabel()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        ForeColor = Theme.TextDim;
        TabStop = false;
    }

    protected override void OnTextChanged(EventArgs e)
    {
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent?.BackColor ?? Theme.Panel);
        var flags = TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter;
        flags |= Align switch
        {
            ContentAlignment.MiddleLeft => TextFormatFlags.Left,
            ContentAlignment.MiddleRight => TextFormatFlags.Right,
            _ => TextFormatFlags.HorizontalCenter,
        };
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ForeColor, flags);
    }
}

public class FlatButton : Control
{
    public bool Checkable;
    public bool Checked { get => _checked; set { if (_checked == value) return; _checked = value; Invalidate(); } }
    private bool _checked, _hover, _down;

    public Color AccentColor = Theme.Accent;

    public FlatButton(string text)
    {
        Text = text;
        Font = Theme.UiFont;
        ForeColor = Theme.Text;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        TabStop = false;
    }

    protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = _down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }

    protected override void OnClick(EventArgs e)
    {
        if (Checkable) Checked = !Checked;
        base.OnClick(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Panel);
        var r = new Rectangle(0, 0, Width - 1, Height - 1);
        Color fill = _checked ? AccentColor
                   : _down ? Theme.Hover
                   : _hover ? Theme.Hover
                   : Theme.PanelAlt;
        Theme.Fill(g, r, fill);
        Color fg = _checked
            ? (AccentColor.GetBrightness() > 0.6f ? Color.Black : Color.White)
            : Enabled ? ForeColor : Theme.TextDim;
        TextRenderer.DrawText(g, Text, Font, r, fg,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }
}

public class DarkSlider : Control
{
    private double _value, _min, _max = 1;
    private bool _drag;

    public event EventHandler ValueChanged;
    public event EventHandler DragEnded;

    public Color FillColor = Theme.Accent;
    public double[] Ticks = Array.Empty<double>();

    public double Minimum { get => _min; set { _min = value; Invalidate(); } }
    public double Maximum { get => _max; set { _max = Math.Max(value, _min + 1e-9); Invalidate(); } }

    public double Value
    {
        get => _value;
        set
        {
            double v = Math.Clamp(value, _min, _max);
            if (Math.Abs(v - _value) < 1e-9) return;
            _value = v;
            Invalidate();
        }
    }

    public bool Dragging => _drag;

    public DarkSlider()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        TabStop = false;
        Cursor = Cursors.Hand;
    }

    private void SetFromMouse(int x)
    {
        double t = Math.Clamp((x - 6.0) / Math.Max(1, Width - 12), 0, 1);
        double v = _min + t * (_max - _min);
        if (Math.Abs(v - _value) < 1e-9) return;
        _value = v;
        Invalidate();
        ValueChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) { _drag = true; SetFromMouse(e.X); }
        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_drag) SetFromMouse(e.X);
        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (_drag) { _drag = false; DragEnded?.Invoke(this, EventArgs.Empty); }
        base.OnMouseUp(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Panel);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        int cy = Height / 2;
        var track = new Rectangle(6, cy - 2, Math.Max(1, Width - 12), 4);
        Theme.Fill(g, track, Theme.PanelAlt);

        double t = (_value - _min) / (_max - _min);
        int px = track.X + (int)(t * track.Width);
        if (px > track.X)
            Theme.Fill(g, new Rectangle(track.X, track.Y, px - track.X, track.Height), FillColor);

        using (var tickPen = new Pen(Color.FromArgb(120, 200, 200, 210)))
            foreach (double tk in Ticks)
            {
                int tx = track.X + (int)(Math.Clamp(tk, 0, 1) * track.Width);
                g.DrawLine(tickPen, tx, cy - 7, tx, cy - 4);
            }

        using var knob = new SolidBrush(Enabled ? Color.White : Theme.TextDim);
        g.FillEllipse(knob, px - 5, cy - 5, 10, 10);
    }
}
