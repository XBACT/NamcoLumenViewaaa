using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace NamcoLumenViewaaa.UI;

public class DarkList : Control
{
    public class Item
    {
        public string Text;
        public string Sub;
        public string Path;
        public object Tag;
        public Color Dot = Color.Empty;
        public bool Header;
        public bool Collapsed;
        public int Indent;
        public bool Dim;
    }

    public static void NumberHeaders(List<Item> items)
    {
        for (int i = 0; i < items.Count; i++)
        {
            if (!items[i].Header) continue;
            int n = 0;
            for (int j = i + 1; j < items.Count && !items[j].Header; j++) n++;
            items[i].Sub = n > 0 ? n.ToString() : null;
        }
    }

    public readonly List<Item> Items = new();
    public int ItemHeight = 24;
    public int HeaderHeight = 22;

    private int _selected = -1, _hover = -1, _current = -1;
    private bool _hoverArrow;
    private int _scroll;
    private bool _barDrag;
    private int _barDragOffset;

    public event EventHandler SelectionChanged;
    public event EventHandler ItemActivated;

    public DarkList()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Panel;
        Font = Theme.UiFont;
        TabStop = true;
        ApplyMetrics();
    }

    private void ApplyMetrics()
    {
        ItemHeight = Font.Height + 8;
        HeaderHeight = Font.Height + 8;
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        ApplyMetrics();
        Invalidate();
    }

    public int SelectedIndex
    {
        get => _selected;
        set
        {
            int v = value >= 0 && value < Items.Count ? value : -1;
            if (v == _selected) return;
            _selected = v;
            EnsureVisible(v);
            Invalidate();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public Item SelectedItem => _selected >= 0 && _selected < Items.Count ? Items[_selected] : null;

    public object CurrentTag
    {
        get => _current >= 0 && _current < Items.Count ? Items[_current].Tag : null;
        set
        {
            int v = value == null ? -1 : Items.FindIndex(i => Equals(i.Tag, value));
            if (v == _current) return;
            _current = v;
            Invalidate();
        }
    }

    public void SetItems(IEnumerable<Item> items, object keepTag = null)
    {
        CloseEdit();
        Items.Clear();
        Items.AddRange(items);
        _selected = keepTag == null ? -1 : Items.FindIndex(i => Equals(i.Tag, keepTag));
        _current = _selected;
        _hover = -1;
        _scroll = 0;
        RebuildVisibility();
        if (_selected >= 0) EnsureVisible(_selected);
        Invalidate();
    }


    private bool[] _shown = Array.Empty<bool>();

    private void RebuildVisibility()
    {
        if (_shown.Length != Items.Count) _shown = new bool[Items.Count];
        bool hide = false;
        for (int i = 0; i < Items.Count; i++)
        {
            if (Items[i].Header) { hide = Items[i].Collapsed; _shown[i] = true; }
            else _shown[i] = !hide;
        }
    }

    private bool Shown(int i)
    {
        if (_shown.Length != Items.Count) RebuildVisibility();
        return _shown[i];
    }

    public int HeaderOf(int index)
    {
        for (int i = Math.Min(index, Items.Count - 1); i >= 0; i--)
            if (Items[i].Header) return i;
        return -1;
    }

    public void ToggleHeader(int index, bool? collapse = null)
    {
        if (index < 0 || index >= Items.Count || !Items[index].Header) return;
        bool want = collapse ?? !Items[index].Collapsed;
        if (Items[index].Collapsed == want) return;
        Items[index].Collapsed = want;
        AfterVisibilityChanged();
    }

    public void SetAllCollapsed(bool collapsed)
    {
        foreach (var it in Items)
            if (it.Header) it.Collapsed = collapsed;
        AfterVisibilityChanged();
    }

    private void AfterVisibilityChanged()
    {
        RebuildVisibility();
        FixSelection();
        _hover = -1;
        _hoverArrow = false;
        _scroll = Math.Clamp(_scroll, 0, MaxScroll);
        if (_selected >= 0) EnsureVisible(_selected);
        if (IsHandleCreated) UpdateHover(PointToClient(MousePosition));
        LayoutEditor();
        Invalidate();
    }

    private void FixSelection()
    {
        if (_selected < 0 || _selected >= Items.Count || Shown(_selected)) return;
        for (int i = _selected; i < Items.Count; i++)
            if (Shown(i) && !Items[i].Header) { _selected = i; return; }
        for (int i = _selected; i >= 0; i--)
            if (Shown(i) && !Items[i].Header) { _selected = i; return; }
        _selected = -1;
    }

    private int RowHeight(int i)
        => !Shown(i) ? 0 : Items[i].Header ? HeaderHeight : ItemHeight;

    private int TotalHeight()
    {
        int t = 0;
        for (int i = 0; i < Items.Count; i++) t += RowHeight(i);
        return t + 4;
    }

    private int RowTop(int index)
    {
        int t = 2;
        for (int i = 0; i < index && i < Items.Count; i++) t += RowHeight(i);
        return t;
    }

    private int IndexAt(int y)
    {
        int t = 2 - _scroll;
        for (int i = 0; i < Items.Count; i++)
        {
            int hgt = RowHeight(i);
            if (hgt > 0 && y >= t && y < t + hgt) return i;
            t += hgt;
        }
        return -1;
    }

    private int MaxScroll => Math.Max(0, TotalHeight() - ClientSize.Height);


    private const int ArrowCenterX = 13;
    private const int ArrowBox = 15;

    private static Rectangle ArrowBoxAt(int rowTop, int rowHeight)
        => new(ArrowCenterX - ArrowBox / 2, rowTop + rowHeight / 2 - 1 - ArrowBox / 2, ArrowBox, ArrowBox);

    private Rectangle ArrowRect(int index)
    {
        if (index < 0 || index >= Items.Count || !Items[index].Header || !Shown(index))
            return Rectangle.Empty;
        return ArrowBoxAt(RowTop(index) - _scroll, RowHeight(index));
    }

    private void UpdateHover(Point p)
    {
        int i = IndexAt(p.Y);
        bool arrow = i >= 0 && Items[i].Header && ArrowRect(i).Contains(p);
        if (i == _hover && arrow == _hoverArrow) return;
        _hover = i;
        _hoverArrow = arrow;
        Cursor = arrow ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    public void EnsureVisible(int index)
    {
        if (index < 0 || index >= Items.Count || !Shown(index)) return;
        int top = RowTop(index), hgt = RowHeight(index);
        if (top < _scroll) _scroll = top;
        else if (top + hgt > _scroll + ClientSize.Height) _scroll = top + hgt - ClientSize.Height;
        _scroll = Math.Clamp(_scroll, 0, MaxScroll);
    }

    public void MoveSelection(int delta)
    {
        if (MoveHighlight(delta)) Activate();
    }

    public bool MoveHighlight(int delta)
    {
        if (Items.Count == 0 || delta == 0) return false;
        int i = _selected < 0 ? (delta > 0 ? -1 : Items.Count) : _selected;
        int step = Math.Sign(delta), remaining = Math.Abs(delta);
        int last = -1;
        while (remaining > 0)
        {
            i += step;
            if (i < 0 || i >= Items.Count) break;
            if (Items[i].Header || !Shown(i)) continue;
            last = i;
            remaining--;
        }
        if (last < 0 || last == _selected) return false;
        SelectedIndex = last;
        return true;
    }

    public bool MoveToEnd(bool last)
    {
        for (int i = 0; i < Items.Count; i++)
        {
            int j = last ? Items.Count - 1 - i : i;
            if (Items[j].Header || !Shown(j)) continue;
            if (j == _selected) return false;
            SelectedIndex = j;
            return true;
        }
        return false;
    }

    public void Activate()
    {
        if (SelectedItem != null) ItemActivated?.Invoke(this, EventArgs.Empty);
    }

    private int PageStep => Math.Max(1, ClientSize.Height / Math.Max(1, ItemHeight) - 1);

    protected override bool IsInputKey(Keys keyData) => (keyData & Keys.KeyCode) switch
    {
        Keys.Up or Keys.Down or Keys.PageUp or Keys.PageDown or Keys.Home or Keys.End or
        Keys.Enter or Keys.Left or Keys.Right => true,
        _ => base.IsInputKey(keyData),
    };

    protected override void OnKeyDown(KeyEventArgs e)
    {
        switch (e.KeyCode)
        {
            case Keys.Up: MoveHighlight(-1); break;
            case Keys.Down: MoveHighlight(1); break;
            case Keys.PageUp: MoveHighlight(-PageStep); break;
            case Keys.PageDown: MoveHighlight(PageStep); break;
            case Keys.Home: MoveToEnd(false); break;
            case Keys.End: MoveToEnd(true); break;
            case Keys.Enter: Activate(); if (SelectedItem != null) ItemEditRequested?.Invoke(this, EventArgs.Empty); break;
            case Keys.Left when e.Control: SetAllCollapsed(true); break;
            case Keys.Right when e.Control: SetAllCollapsed(false); break;
            case Keys.Left: ToggleHeader(HeaderOf(_selected), true); break;
            case Keys.Right: ToggleHeader(HeaderOf(_selected), false); break;
            default: base.OnKeyDown(e); return;
        }
        e.Handled = e.SuppressKeyPress = true;
    }

    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }


    private Rectangle BarRect()
    {
        int total = TotalHeight(), view = ClientSize.Height;
        if (total <= view) return Rectangle.Empty;
        int h = Math.Max(28, view * view / total);
        int y = MaxScroll <= 0 ? 0 : (view - h) * _scroll / MaxScroll;
        return new Rectangle(ClientSize.Width - 8, y, 6, h);
    }

    private void SetScroll(int value)
    {
        _scroll = Math.Clamp(value, 0, MaxScroll);
        LayoutEditor();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        SetScroll(_scroll - e.Delta / 120 * ItemHeight * 3);
        UpdateHover(PointToClient(MousePosition));
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        Focus();
        var bar = BarRect();
        if (!bar.IsEmpty && e.X >= ClientSize.Width - 12)
        {
            if (bar.Contains(e.Location)) { _barDrag = true; _barDragOffset = e.Y - bar.Y; }
            else { SetScroll(e.Y * MaxScroll / Math.Max(1, ClientSize.Height)); Invalidate(); }
            return;
        }
        int i = IndexAt(e.Y);
        if (i >= 0 && Items[i].Header)
        {
            if (ArrowRect(i).Contains(e.Location))
            {
                if (ModifierKeys.HasFlag(Keys.Control)) SetAllCollapsed(!Items[i].Collapsed);
                else ToggleHeader(i);
            }
        }
        else if (i >= 0)
        {
            if (i != _selected) { _selected = i; SelectionChanged?.Invoke(this, EventArgs.Empty); }
            Invalidate();
            ItemActivated?.Invoke(this, EventArgs.Empty);
        }
        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_barDrag)
        {
            int view = ClientSize.Height, h = BarRect().Height;
            int y = Math.Clamp(e.Y - _barDragOffset, 0, Math.Max(1, view - h));
            SetScroll(view - h <= 0 ? 0 : y * MaxScroll / (view - h));
            Invalidate();
            return;
        }
        UpdateHover(e.Location);
        base.OnMouseMove(e);
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (Editing) return;
        var bar = BarRect();
        if (!bar.IsEmpty && e.X >= ClientSize.Width - 12) return;
        int i = IndexAt(e.Y);
        if (i < 0 || Items[i].Header) return;
        if (i != _selected)
        {
            _selected = i;
            SelectionChanged?.Invoke(this, EventArgs.Empty);
            Invalidate();
        }
        ItemEditRequested?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseUp(MouseEventArgs e) { _barDrag = false; base.OnMouseUp(e); }
    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = -1;
        _hoverArrow = false;
        Cursor = Cursors.Default;
        Invalidate();
        base.OnMouseLeave(e);
    }
    protected override void OnResize(EventArgs e)
    {
        _scroll = Math.Clamp(_scroll, 0, MaxScroll);
        LayoutEditor();
        base.OnResize(e);
    }


    public class EditEventArgs : EventArgs
    {
        public int Index;
        public Item Item;
        public string Text;
    }

    private Panel _editHost;
    private TextBox _editBox;
    private int _editIndex = -1;
    private string _editStart = "";
    private bool _editClosing;

    public bool Editing => _editIndex >= 0;

    public event EventHandler ItemEditRequested;
    public event EventHandler<EditEventArgs> EditChanged;
    public event EventHandler<EditEventArgs> EditCommitted;
    public event EventHandler<EditEventArgs> EditCancelled;

    public void BeginEditItem(int index, string text)
    {
        if (index < 0 || index >= Items.Count || Items[index].Header || !Shown(index)) return;
        CloseEdit();
        if (_selected != index)
        {
            _selected = index;
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
        EnsureVisible(index);
        _editIndex = index;
        _editStart = text ?? "";

        _editBox = new TextBox
        {
            BorderStyle = BorderStyle.None,
            BackColor = Theme.PanelAlt,
            ForeColor = Theme.Text,
            Font = Font,
            Dock = DockStyle.Fill,
            Multiline = true,
            AcceptsReturn = true,
            ScrollBars = ScrollBars.None,
            Text = _editStart,
        };
        _editBox.KeyDown += OnEditKeyDown;
        _editBox.TextChanged += (_, _) =>
        {
            LayoutEditor();
            EditChanged?.Invoke(this, EditArgs(_editBox.Text));
        };
        _editBox.LostFocus += (_, _) => CommitEdit();

        _editHost = new Panel { BackColor = Theme.PanelAlt, Padding = new Padding(7, 4, 7, 4) };
        _editHost.Controls.Add(_editBox);
        Controls.Add(_editHost);
        LayoutEditor();
        _editBox.Focus();
        _editBox.SelectAll();
        Invalidate();
    }

    public void CommitEdit() => CloseEditor(1);

    public void CancelEdit() => CloseEditor(2);

    public void CloseEdit() => CloseEditor(0);

    private EditEventArgs EditArgs(string text) => new()
    {
        Index = _editIndex,
        Item = _editIndex >= 0 && _editIndex < Items.Count ? Items[_editIndex] : null,
        Text = text,
    };

    private void CloseEditor(int mode)
    {
        if (_editIndex < 0 || _editClosing) return;
        _editClosing = true;
        var args = EditArgs(mode == 2 ? _editStart : _editBox.Text);
        var host = _editHost;
        _editIndex = -1;
        _editHost = null;
        _editBox = null;
        Controls.Remove(host);
        host.Dispose();
        _editClosing = false;
        if (mode == 1) EditCommitted?.Invoke(this, args);
        else if (mode == 2) EditCancelled?.Invoke(this, args);
        Invalidate();
    }

    private void OnEditKeyDown(object sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape) CancelEdit();
        else if (e.KeyCode == Keys.Enter && !e.Shift) CommitEdit();
        else return;
        if (CanFocus) Focus();
        e.Handled = e.SuppressKeyPress = true;
    }

    private void LayoutEditor()
    {
        if (_editIndex < 0 || _editHost == null) return;
        int rows = Math.Clamp(_editBox.GetLineFromCharIndex(_editBox.TextLength) + 1, 1, 8);
        int h = Math.Max(ItemHeight, rows * Font.Height + 9);
        int w = Math.Max(60, ClientSize.Width - 6 - (BarRect().IsEmpty ? 0 : 8));
        int y = RowTop(_editIndex) - _scroll;
        y = Math.Clamp(y, 0, Math.Max(0, ClientSize.Height - h));
        _editHost.Bounds = new Rectangle(3, y, w, h);
    }


    private static Point[] TriangleAt(int x, int cy, bool collapsed)
    {
        const int r = 4;
        return collapsed
            ? new[] { new Point(x, cy - r), new Point(x + r + 1, cy), new Point(x, cy + r) }
            : new[] { new Point(x - 1, cy - r + 1), new Point(x + 2 * r + 1, cy - r + 1), new Point(x + r, cy + r) };
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        int w = ClientSize.Width;
        int y = 2 - _scroll;
        bool hasBar = !BarRect().IsEmpty;
        int right = w - (hasBar ? 14 : 6);
        bool focus = Focused || ContainsFocus;

        for (int i = 0; i < Items.Count; i++)
        {
            var it = Items[i];
            int hgt = RowHeight(i);
            if (hgt == 0) continue;
            if (y + hgt < 0) { y += hgt; continue; }
            if (y > ClientSize.Height) break;

            if (it.Header)
            {
                bool hotArrow = i == _hover && _hoverArrow;
                if (hotArrow) Theme.Fill(g, ArrowBoxAt(y, hgt), Theme.Hover);

                var tri = TriangleAt(10, y + hgt / 2 - 1, it.Collapsed);
                using (var b = new SolidBrush(hotArrow ? Theme.Text : Theme.TextDim))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.FillPolygon(b, tri);
                    g.SmoothingMode = SmoothingMode.Default;
                }

                int headSubW = 0;
                if (!string.IsNullOrEmpty(it.Sub))
                {
                    headSubW = TextRenderer.MeasureText(g, it.Sub, Theme.UiFontSmall).Width + 8;
                    TextRenderer.DrawText(g, it.Sub, Theme.UiFontSmall,
                        new Rectangle(right - headSubW, y, headSubW, hgt), Theme.TextDim,
                        TextFormatFlags.Right | TextFormatFlags.Bottom | TextFormatFlags.NoPrefix);
                }
                TextRenderer.DrawText(g, it.Text, Theme.UiFontSmall,
                    new Rectangle(24, y, Math.Max(4, right - 24 - headSubW), hgt),
                    hotArrow ? Theme.Text : Theme.TextDim,
                    TextFormatFlags.Left | TextFormatFlags.Bottom |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

                using var pen = new Pen(Theme.Line);
                g.DrawLine(pen, 10, y + hgt - 2, right, y + hgt - 2);
                y += hgt;
                continue;
            }

            bool cur = i == _current, sel = i == _selected, hot = i == _hover;
            var row = new Rectangle(3, y + 1, right - 1, hgt - 2);
            if (cur) Theme.Fill(g, row, Color.FromArgb(86, 240, 122, 42));
            else if (sel) Theme.Fill(g, row, Color.FromArgb(focus ? 46 : 26, 210, 214, 224));
            else if (hot) Theme.Fill(g, row, Theme.Hover);
            if (cur) Theme.Fill(g, new Rectangle(3, y + 1, 3, hgt - 2), Theme.Accent);
            if (sel && !cur) Theme.Fill(g, new Rectangle(3, y + 1, 3, hgt - 2), Theme.Text);
            if (sel && focus) Theme.Outline(g, row, Color.FromArgb(140, 210, 214, 224));

            int x = 12 + it.Indent * 12;
            if (it.Dot != Color.Empty)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using var b = new SolidBrush(it.Dot);
                g.FillEllipse(b, x, y + hgt / 2 - 3, 6, 6);
                g.SmoothingMode = SmoothingMode.Default;
                x += 13;
            }

            int subW = 0;
            if (!string.IsNullOrEmpty(it.Sub))
            {
                subW = TextRenderer.MeasureText(g, it.Sub, Theme.UiFontSmall).Width + 8;
                TextRenderer.DrawText(g, it.Sub, Theme.UiFontSmall,
                    new Rectangle(right - subW, y, subW, hgt), cur ? Theme.Accent : Theme.TextDim,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }

            if (!string.IsNullOrEmpty(it.Path))
            {
                int pw = TextRenderer.MeasureText(g, it.Path, Font).Width;
                TextRenderer.DrawText(g, it.Path, Font, new Rectangle(x, y, pw + 4, hgt),
                    Theme.TextDim, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                x += pw;
            }

            TextRenderer.DrawText(g, it.Text, cur ? Theme.UiFontBold : Font,
                new Rectangle(x, y, Math.Max(4, right - subW - x), hgt),
                cur ? Color.White : it.Dim ? Theme.TextDim : Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            y += hgt;
        }

        var bar = BarRect();
        if (!bar.IsEmpty)
            Theme.Fill(g, bar, _barDrag ? Theme.Accent : Color.FromArgb(90, 255, 255, 255));

        if (focus)
            using (var b = new SolidBrush(Theme.Accent))
                g.FillRectangle(b, 0, 0, 2, ClientSize.Height);
    }
}
