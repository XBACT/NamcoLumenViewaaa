using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using NamcoLumenViewaaa.Formats;

namespace NamcoLumenViewaaa.UI;

public class MainForm : Form
{
    private readonly RenderView _view = new() { Dock = DockStyle.Fill };

    private readonly Panel _header = new() { Dock = DockStyle.Top, Height = 44, BackColor = Theme.Panel };
    private readonly Label _title = new() { AutoSize = false, Dock = DockStyle.Fill };

    private readonly Panel _left = new() { Dock = DockStyle.Left, Width = 268, BackColor = Theme.Panel };
    private readonly TextBox _filter = new();
    private readonly DarkList _files = new() { Dock = DockStyle.Fill };
    private readonly Label _fileCount = new() { Dock = DockStyle.Bottom, Height = 22 };

    private readonly Panel _right = new() { Dock = DockStyle.Right, Width = 258, BackColor = Theme.Panel };
    private readonly InfoPanel _info = new() { Dock = DockStyle.Top, Height = 132 };
    private readonly Panel _tabs = new() { Dock = DockStyle.Top, Height = 32, BackColor = Theme.Panel };
    private readonly DarkList _detail = new() { Dock = DockStyle.Fill };
    private readonly FlatButton _tabState = new(Lang.TabState);
    private readonly FlatButton _tabAtlas = new(Lang.TabAtlas);
    private readonly FlatButton _tabText = new(Lang.TabText);
    private readonly FlatButton _tabOverlap = new(Lang.TabOverlap);

    private readonly Panel _bottom = new() { Dock = DockStyle.Bottom, Height = 48, BackColor = Theme.Panel };
    private readonly FlatButton _play = new("▶");
    private readonly FlatButton _prev = new("◀|");
    private readonly FlatButton _next = new("|▶");
    private readonly FlatButton _home = new("|◀◀");
    private readonly DarkSlider _seek = new();
    private readonly DarkLabel _frameLabel = new();
    private readonly FlatButton _speedBtn = new("1.0x");
    private readonly FlatButton _loopBtn = new(Lang.BtnLoop) { Checkable = true, Checked = true };
    private readonly FlatButton _ignoreStopBtn = new(Lang.BtnIgnoreStop) { Checkable = true };

    private NulmPlayback _pb;
    private string _currentPath;
    private string _rootFolder;
    private readonly List<string> _allFiles = new();

    private bool _playing, _closing, _seeking;
    private float _speed = 1f;
    private int _detailTab;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private long _nextTick;

    private readonly Dictionary<int, string> _textOriginals = new();
    private readonly Dictionary<int, string> _textEdits = new();
    private NulmText _editTarget;
    private string _editStart;
    private bool _editStartEdited;

    private static readonly float[] Speeds = { 0.125f, 0.25f, 0.5f, 1f, 2f, 4f };
    private int _speedIndex = 3;
    private float _lastFitZoom = -1f;

    public MainForm(string openArg)
    {
        Text = "NamcoLumenViewaaa";
        BackColor = Theme.Bg;
        ClientSize = new Size(1440, 860);
        MinimumSize = new Size(760, 480);
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;
        AllowDrop = true;
        Font = Theme.UiFont;
        ForeColor = Theme.Text;
        DoubleBuffered = true;

        BuildHeader();
        BuildLeft();
        BuildRight();
        BuildBottom();
        ApplyTexts();
        Lang.Changed += OnLangChanged;

        Controls.Add(_view);
        Controls.Add(new Splitter { Dock = DockStyle.Left, Width = 4, BackColor = Theme.Bg, MinExtra = 320, MinSize = 160 });
        Controls.Add(_left);
        Controls.Add(new Splitter { Dock = DockStyle.Right, Width = 4, BackColor = Theme.Bg, MinExtra = 320, MinSize = 160 });
        Controls.Add(_right);
        Controls.Add(_bottom);
        Controls.Add(_header);

        foreach (Control c in new Control[] { this, _view, _files, _left, _right, _bottom, _header, _detail, _info })
        {
            c.AllowDrop = true;
            c.DragEnter += OnDragEnter;
            c.DragDrop += OnDragDrop;
        }

        KeyDown += OnKeyDown;

        Load += (_, _) =>
        {
            Theme.DarkTitleBar(this);
            timeBeginPeriod(1);
            Application.Idle += OnAppIdle;
            StartUp(openArg);
            _view.Select();
        };
        FormClosed += (_, _) =>
        {
            _closing = true;
            Lang.Changed -= OnLangChanged;
            Application.Idle -= OnAppIdle;
            timeEndPeriod(1);
            _pb?.Dispose();
        };
    }


    private void BuildHeader()
    {
        _title.Font = Theme.UiFont;
        _title.ForeColor = Theme.Text;
        _title.Padding = new Padding(14, 0, 0, 0);
        _title.TextAlign = ContentAlignment.MiddleLeft;
        _title.Text = Lang.DropPrompt;
        _title.UseMnemonic = false;

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(0, 8, 10, 8),
            BackColor = Theme.Panel,
        };

        FlatButton Mk(int width, EventHandler click, bool checkable = false)
        {
            var b = new FlatButton("") { Size = new Size(width, 28), Checkable = checkable, Margin = new Padding(3, 0, 0, 0) };
            b.Click += click;
            buttons.Controls.Add(b);
            return b;
        }

        _folderBtn = Mk(68, (_, _) => PickFolder());
        _bgBtn = Mk(52, (_, _) => CycleBackdrop());
        _stageBtn = Mk(48, (_, _) =>
        {
            _view.ShowStageFrame = _stageBtn.Checked;
            _view.Invalidate();
        }, checkable: true);
        _stageBtn.Checked = true;
        _slotBtn = Mk(76, (_, _) =>
        {
            _view.MarkSlots = _slotBtn.Checked;
            _view.Invalidate();
        }, checkable: true);
        _slotBtn.Checked = true;
        _pngBtn = Mk(48, (_, _) => SavePng());
        _pngBtn.Text = "PNG";
        _aup2Btn = Mk(56, (_, _) => SaveAup2());
        _aup2Btn.Text = "AUP2";
        _helpBtn = Mk(32, (_, _) => ToggleHelp());
        _helpBtn.Text = "?";
        _langBtn = Mk(56, (_, _) => Lang.Toggle());

        _header.Controls.Add(_title);
        _header.Controls.Add(buttons);
        _header.Paint += (s, e) =>
        {
            using var pen = new Pen(Theme.Line);
            e.Graphics.DrawLine(pen, 0, _header.Height - 1, _header.Width, _header.Height - 1);
        };
    }

    private FlatButton _folderBtn, _bgBtn, _stageBtn, _slotBtn, _pngBtn, _aup2Btn, _helpBtn, _langBtn;
    private readonly ToolTip _tips = new() { AutoPopDelay = 8000, InitialDelay = 500, ReshowDelay = 200 };

    private void ApplyTexts()
    {
        _folderBtn.Text = Lang.BtnFolder;
        _bgBtn.Text = Lang.BackdropName(_view.Backdrop);
        _stageBtn.Text = Lang.BtnStage;
        _slotBtn.Text = Lang.BtnSlots;
        _langBtn.Text = Lang.BtnLang;

        _tips.SetToolTip(_folderBtn, Lang.TipFolder);
        _tips.SetToolTip(_bgBtn, Lang.TipBg);
        _tips.SetToolTip(_stageBtn, Lang.TipStage);
        _tips.SetToolTip(_slotBtn, Lang.TipSlots);
        _tips.SetToolTip(_pngBtn, Lang.TipPng);
        _tips.SetToolTip(_aup2Btn, Lang.TipAup2);
        _tips.SetToolTip(_helpBtn, Lang.TipHelp);
        _tips.SetToolTip(_langBtn, Lang.TipLang);

        _filter.PlaceholderText = Lang.FilterPlaceholder;

        _tabState.Text = Lang.TabState;
        _tabAtlas.Text = Lang.TabAtlas;
        _tabText.Text = Lang.TabText;
        _tabOverlap.Text = Lang.TabOverlap;
        _tips.SetToolTip(_tabOverlap, Lang.TipTabOverlap);
        _tips.SetToolTip(_tabText, Lang.TipTabText);

        _loopBtn.Text = Lang.BtnLoop;
        _ignoreStopBtn.Text = Lang.BtnIgnoreStop;
        _tips.SetToolTip(_play, Lang.TipPlay);
        _tips.SetToolTip(_home, Lang.TipHome);
        _tips.SetToolTip(_prev, Lang.TipPrev);
        _tips.SetToolTip(_next, Lang.TipNext);
        _tips.SetToolTip(_speedBtn, Lang.TipSpeed);
        _tips.SetToolTip(_loopBtn, Lang.TipLoop);
        _tips.SetToolTip(_ignoreStopBtn, Lang.TipIgnoreStop);

        _folderBtn.Width = FitWidth(_folderBtn, 56);
        _bgBtn.Width = FitWidth(_bgBtn, 52);
        _stageBtn.Width = FitWidth(_stageBtn, 44);
        _slotBtn.Width = FitWidth(_slotBtn, 60);
        _langBtn.Width = FitWidth(_langBtn, 48);
        _loopBtn.Width = FitWidth(_loopBtn, 52);
        _ignoreStopBtn.Width = FitWidth(_ignoreStopBtn, 68);
        LayoutTabs();
        LayoutBottom();
    }

    private static int FitWidth(FlatButton b, int min)
        => Math.Max(min, TextRenderer.MeasureText(b.Text, b.Font).Width + 18);

    private void LayoutTabs()
    {
        var btns = new[] { _tabState, _tabAtlas, _tabText, _tabOverlap };
        int avail = _tabs.ClientSize.Width > 0 ? _tabs.ClientSize.Width : _right.Width;
        int Width(FlatButton b, int pad, int min)
            => Math.Max(min, TextRenderer.MeasureText(b.Text, b.Font).Width + pad);

        int pad = 18, min = 52;
        if (btns.Sum(b => Width(b, pad, min)) + (btns.Length - 1) * 4 + 12 > avail)
        {
            pad = 8;
            min = 40;
        }
        int x = 8;
        foreach (var btn in btns)
        {
            btn.Bounds = new Rectangle(x, 3, Width(btn, pad, min), 25);
            x += btn.Width + 4;
        }
    }

    private void OnLangChanged(object sender, EventArgs e)
    {
        ApplyTexts();
        RefreshFileList();
        UpdateTitle();
        UpdateInfo();
        RefreshDetail();
        _view.Invalidate();
    }

    private void BuildLeft()
    {
        var filterHost = new Panel { Dock = DockStyle.Top, Height = 40, BackColor = Theme.Panel, Padding = new Padding(10, 8, 10, 4) };
        _filter.BorderStyle = BorderStyle.None;
        _filter.BackColor = Theme.PanelAlt;
        _filter.ForeColor = Theme.Text;
        _filter.Font = Theme.UiFont;
        _filter.Dock = DockStyle.Fill;
        _filter.TextChanged += (_, _) => RefreshFileList();
        var pad = new Panel { Dock = DockStyle.Fill, BackColor = Theme.PanelAlt, Padding = new Padding(8, 5, 8, 5) };
        pad.Controls.Add(_filter);
        filterHost.Controls.Add(pad);

        _fileCount.Font = Theme.UiFontSmall;
        _fileCount.ForeColor = Theme.TextDim;
        _fileCount.TextAlign = ContentAlignment.MiddleLeft;
        _fileCount.Padding = new Padding(12, 0, 0, 4);

        _files.ItemActivated += (_, _) =>
        {
            if (_files.SelectedItem?.Tag is string p && p != _currentPath) LoadNulm(p);
        };

        _left.Controls.Add(_files);
        _left.Controls.Add(_fileCount);
        _left.Controls.Add(filterHost);
        _left.Paint += (s, e) =>
        {
            using var pen = new Pen(Theme.Line);
            e.Graphics.DrawLine(pen, _left.Width - 1, 0, _left.Width - 1, _left.Height);
        };
    }

    private void BuildRight()
    {
        int tab = 0;
        foreach (var btn in new[] { _tabState, _tabAtlas, _tabText, _tabOverlap })
        {
            btn.Checkable = false;
            int t = tab++;
            btn.Click += (_, _) => SetDetailTab(t);
            _tabs.Controls.Add(btn);
        }
        LayoutTabs();
        _tabState.Checked = true;

        _detail.ItemActivated += (_, _) => OnDetailActivated();

        _detail.ItemEditRequested += (_, _) => BeginTextEdit();
        _detail.EditChanged += (_, e) => OnTextEditChanged(e);
        _detail.EditCommitted += (_, e) => OnTextEditFinished(e, commit: true);
        _detail.EditCancelled += (_, e) => OnTextEditFinished(e, commit: false);

        _right.Controls.Add(_detail);
        _right.Controls.Add(_tabs);
        _right.Controls.Add(_info);
        _right.Paint += (s, e) =>
        {
            using var pen = new Pen(Theme.Line);
            e.Graphics.DrawLine(pen, 0, 0, 0, _right.Height);
        };
    }

    private void BuildBottom()
    {
        _bottom.Paint += (s, e) =>
        {
            using var pen = new Pen(Theme.Line);
            e.Graphics.DrawLine(pen, 0, 0, _bottom.Width, 0);
        };

        _play.Size = new Size(44, 30);
        _play.AccentColor = Theme.Accent;
        _play.Click += (_, _) => TogglePlay();

        _home.Size = new Size(34, 30);
        _home.Click += (_, _) => SeekTo(0);

        _prev.Size = new Size(34, 30);
        _prev.Click += (_, _) => StepFrames(-1);

        _next.Size = new Size(34, 30);
        _next.Click += (_, _) => StepFrames(1);

        _seek.Height = 30;
        _seek.ValueChanged += (_, _) =>
        {
            if (_pb == null || _seeking) return;
            int f = (int)Math.Round(_seek.Value);
            if (f == _pb.GlobalFrame) return;
            SeekTo(f);
        };

        _frameLabel.Size = new Size(96, 30);
        _frameLabel.Font = Theme.MonoFont;
        _frameLabel.Text = "-- / --";

        _speedBtn.Size = new Size(52, 30);
        _speedBtn.Click += (_, _) => CycleSpeed();

        _loopBtn.Size = new Size(56, 30);

        _ignoreStopBtn.Size = new Size(72, 30);
        _ignoreStopBtn.Click += (_, _) =>
        {
            if (_pb == null) return;
            _pb.IgnoreStops = _ignoreStopBtn.Checked;
            SeekTo(0);
        };

        _bottom.Controls.AddRange(new Control[]
        { _play, _home, _prev, _next, _seek, _frameLabel, _speedBtn, _loopBtn, _ignoreStopBtn });
        _bottom.Resize += (_, _) => LayoutBottom();
        LayoutBottom();
    }

    private void LayoutBottom()
    {
        int y = 9, x = 12;
        foreach (var c in new Control[] { _play, _home, _prev, _next })
        {
            c.Location = new Point(x, y);
            x += c.Width + 4;
        }
        int rightX = _bottom.Width - 12;
        foreach (var c in new Control[] { _ignoreStopBtn, _loopBtn, _speedBtn, _frameLabel })
        {
            rightX -= c.Width + 6;
            c.Location = new Point(rightX, y);
        }
        _seek.Bounds = new Rectangle(x + 8, y, Math.Max(40, rightX - x - 20), 30);
    }


    private void StartUp(string openArg)
    {
        if (!string.IsNullOrEmpty(openArg))
        {
            if (Directory.Exists(openArg))
            {
                ScanFolder(openArg, selectFirst: false);
            }
            else if (File.Exists(openArg))
            {
                ScanFolder(FindListRoot(openArg), selectFirst: false);
                LoadNulm(openArg);
            }
        }
        UpdateTransportUi();
    }

    private static string FindListRoot(string nulmPath)
    {
        var dir = new DirectoryInfo(Path.GetDirectoryName(Path.GetFullPath(nulmPath)) ?? ".");
        string best = dir.FullName;
        int bestScore = -1;
        for (int i = 0; i < 4 && dir != null; i++, dir = dir.Parent)
        {
            int score;
            try
            {
                score = dir.EnumerateDirectories()
                           .Count(d => SafeAny(d, "*.nulm") || SafeAny(d, "*.lm") || SafeAny(d, "*.ddp"));
            }
            catch { break; }
            if (score < bestScore) break;
            if (score > bestScore) { bestScore = score; best = dir.FullName; }
        }
        return best;
    }

    private static bool SafeAny(DirectoryInfo dir, string pattern)
    {
        try { return dir.EnumerateFiles(pattern, SearchOption.AllDirectories).Any(); }
        catch { return false; }
    }

    private void PickFolder()
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = Lang.PickFolderTitle,
            UseDescriptionForTitle = true,
            SelectedPath = _rootFolder ?? "",
        };
        if (dlg.ShowDialog(this) == DialogResult.OK) ScanFolder(dlg.SelectedPath, selectFirst: true);
    }

    private void ScanFolder(string folder, bool selectFirst)
    {
        _rootFolder = folder;
        _allFiles.Clear();
        try
        {
            _allFiles.AddRange(Directory.EnumerateFiles(folder, "*.nulm", SearchOption.AllDirectories));
            _allFiles.AddRange(Directory.EnumerateFiles(folder, "*.lm", SearchOption.AllDirectories));
            foreach (var ddp in Directory.EnumerateFiles(folder, "*.ddp", SearchOption.AllDirectories))
            {
                var names = Formats.DdpFile.PeekEntryNames(ddp);
                if (names == null) _allFiles.Add(ddp);
                else _allFiles.AddRange(names.Select(n => ddp + "::" + n));
            }
        }
        catch (Exception ex) { _view.ErrorText = ex.Message; }
        _allFiles.Sort(StringComparer.OrdinalIgnoreCase);
        RefreshFileList();
        if (selectFirst && _allFiles.Count > 0) LoadNulm(_allFiles[0]);
    }

    private void RefreshFileList()
    {
        string q = _filter.Text.Trim();
        var items = new List<DarkList.Item>();
        string lastDir = null;
        int shown = 0;
        foreach (var path in _allFiles)
        {
            string rel = Path.GetRelativePath(_rootFolder ?? ".", path).Replace('\\', '/');
            int sep = rel.IndexOf("::", StringComparison.Ordinal);
            if (sep >= 0)
            {
                int parent = rel.LastIndexOf('/', Math.Max(0, sep - 1));
                rel = (parent < 0 ? "" : rel[..(parent + 1)]) + rel[(sep + 2)..];
            }
            if (q.Length > 0 && rel.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
            int slash = rel.LastIndexOf('/');
            string dir = slash < 0 ? Lang.DirRoot : rel[..slash];
            if (dir != lastDir)
            {
                items.Add(new DarkList.Item { Text = dir, Header = true });
                lastDir = dir;
            }
            items.Add(new DarkList.Item
            {
                Text = Path.GetFileNameWithoutExtension(path),
                Tag = path,
                Dot = path.Contains("::", StringComparison.Ordinal)
                      || path.EndsWith(".ddp", StringComparison.OrdinalIgnoreCase)
                      || File.Exists(Path.ChangeExtension(path, ".nutexb"))
                      || File.Exists(Path.ChangeExtension(path, ".nut"))
                      || Directory.EnumerateFiles(Path.GetDirectoryName(path) ?? ".", "*.nut").Any()
                    ? Theme.Good : Color.FromArgb(180, 90, 90),
            });
            shown++;
        }
        DarkList.NumberHeaders(items);
        _files.SetItems(items, _currentPath);
        _fileCount.Text = _rootFolder == null
            ? Lang.NoFolder
            : Lang.FileCount(shown, _allFiles.Count, Path.GetFileName(_rootFolder.TrimEnd('\\', '/')));
    }

    private void LoadNulm(string path)
    {
        bool wasPlaying = _playing;
        _playing = false;
        var old = _pb;
        Cursor = Cursors.WaitCursor;
        try
        {
            BitmapFont.FontDir ??= FindFontDir(path.Split("::")[0]);
            var pb = new NulmPlayback(path, measureView: true) { IgnoreStops = _ignoreStopBtn.Checked };
            if (_ignoreStopBtn.Checked) pb.Seek(0);
            _pb = pb;
            _view.ErrorText = null;
        }
        catch (Exception ex)
        {
            _pb = null;
            _view.ErrorText = $"{Path.GetFileName(path)}\n{ex.Message}";
        }
        finally { Cursor = Cursors.Default; }
        old?.Dispose();

        _currentPath = path;
        _view.Playback = _pb;
        _view.AtlasIndex = -1;
        _view.FitToWindow();
        _lastFitZoom = _view.Zoom;

        int idx = _files.Items.FindIndex(i => (string)i.Tag == path);
        if (idx >= 0) _files.SelectedIndex = idx;
        _files.CurrentTag = path;

        UpdateTitle();
        UpdateInfo();
        ResetTextEdits();
        _overlapTree = null;
        _overlapRows.Clear();
        _showAllRow = null;
        RefreshDetail();
        UpdateTransportUi();
        UpdateSeekTicks();

        _playing = wasPlaying && _pb != null;
        _play.Text = _playing ? "❚❚" : "▶";
        _play.Checked = _playing;
        _nextTick = 0;
        _view.Invalidate();
    }

    private static string FindFontDir(string nulmPath)
    {
        string exeDir = AppContext.BaseDirectory;
        foreach (var cand in new[] { Path.Combine(exeDir, "font"), Path.Combine(exeDir, "Data", "x64", "font") })
            if (HasFont(cand)) return cand;

        var dir = new DirectoryInfo(Path.GetDirectoryName(Path.GetFullPath(nulmPath)) ?? ".");
        for (int i = 0; i < 8 && dir != null; i++, dir = dir.Parent)
        {
            string cand = Path.Combine(dir.FullName, "font");
            if (HasFont(cand)) return cand;
        }
        return null;
    }

    private static bool HasFont(string dir) => File.Exists(Path.Combine(dir, "jp_30.xml"));

    private void UpdateTitle()
    {
        if (_pb == null)
        {
            _title.Text = _currentPath != null
                ? $"{Path.GetFileName(_currentPath)}  —  {Lang.LoadFailedShort}"
                : Lang.DropPrompt;
            Text = "NamcoLumenViewaaa";
            return;
        }
        var m = _pb.Movie;
        _title.Text = $"{Path.GetFileName(_currentPath)}      " +
                      $"{m.Width:0}×{m.Height:0}  ·  {m.FrameRate:0.#}fps  ·  {_pb.EffectiveFrameCount}f";
        Text = $"{Path.GetFileNameWithoutExtension(_currentPath)} — NamcoLumenViewaaa";
    }

    private void UpdateInfo()
    {
        _info.Rows.Clear();
        if (_pb == null) { _info.FitHeight(); _info.Invalidate(); return; }
        var m = _pb.Movie;
        var vr = _pb.ViewRect;
        _info.Rows.Add((Lang.InfoStage, $"{m.Width:0} × {m.Height:0}"));
        if (Math.Abs(vr.Width - m.Width) > 1 || Math.Abs(vr.Height - m.Height) > 1)
            _info.Rows.Add((Lang.InfoView, $"{vr.Width:0} × {vr.Height:0}"));
        _info.Rows.Add((Lang.InfoFrames, $"{_pb.EffectiveFrameCount} {Lang.InfoRootFrames(_pb.FrameCount)}"));
        _info.Rows.Add((Lang.InfoSprites, $"{m.Sprites.Count}  {Lang.InfoRootSprite(_pb.RootCharacterId)}"));
        _info.Rows.Add((Lang.InfoShapes, $"{m.Shapes.Count}"));
        int fromFile = _pb.Atlases.Count(a => a.Source == AtlasSource.File);
        _info.Rows.Add((Lang.InfoAtlases, fromFile == _pb.Atlases.Count
            ? $"{_pb.Atlases.Count}"
            : $"{_pb.Atlases.Count} {Lang.InfoFromFile(fromFile)}"));
        _info.Rows.Add((Lang.InfoTexts, $"{m.Texts.Count}"));
        if (_pb.RuntimeSlotCharacters.Count > 0)
            _info.Rows.Add((Lang.InfoSlots, $"{_pb.RuntimeSlotCharacters.Count}"));
        _info.FitHeight();
        _info.Invalidate();
    }


    private void SetDetailTab(int tab)
    {
        _detailTab = tab;
        _tabState.Checked = tab == 0;
        _tabAtlas.Checked = tab == 1;
        _tabText.Checked = tab == 2;
        _tabOverlap.Checked = tab == 3;
        RefreshDetail();
    }


    private string OriginalText(int characterId)
        => _textOriginals.TryGetValue(characterId, out var s) ? s : "";

    private string CurrentText(int characterId)
        => _textEdits.TryGetValue(characterId, out var s) ? s : OriginalText(characterId);

    private static string TextPreview(string text)
    {
        string plain = text.Replace("\n", " ").Trim();
        if (plain.Length > 40) plain = plain[..40] + "…";
        return plain.Length > 0 ? plain : Lang.EmptyText;
    }

    private static string PlainText(string html)
    {
        string s = System.Text.RegularExpressions.Regex.Replace(html, "<br\\s*/?>|</p>", "\n",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        s = System.Text.RegularExpressions.Regex.Replace(s, "<[^>]*>", "");
        s = s.Replace("&lt;", "<").Replace("&gt;", ">").Replace("&quot;", "\"")
             .Replace("&apos;", "'").Replace("&nbsp;", " ").Replace("&amp;", "&");
        return s.TrimEnd('\n');
    }

    private void ResetTextEdits()
    {
        _editTarget = null;
        _detail.CloseEdit();
        _textOriginals.Clear();
        _textEdits.Clear();
        if (_pb != null)
            foreach (var t in _pb.Movie.Texts)
                _textOriginals[t.CharacterId] = PlainText(
                    t.TextId >= 0 && t.TextId < _pb.Movie.Strings.Count ? _pb.Movie.Strings[t.TextId] : "");
    }

    private void BeginTextEdit()
    {
        if (_pb == null || _detailTab != 2) return;
        if (_detail.SelectedItem?.Tag is not NulmText tx) return;
        _editTarget = tx;
        _editStart = CurrentText(tx.CharacterId);
        _editStartEdited = _textEdits.ContainsKey(tx.CharacterId);
        _detail.BeginEditItem(_detail.SelectedIndex, _editStart);
    }

    private void OnTextEditChanged(DarkList.EditEventArgs e)
    {
        if (_editTarget == null || _pb == null) return;
        ApplyText(_editTarget, e.Text);
    }

    private void OnTextEditFinished(DarkList.EditEventArgs e, bool commit)
    {
        var tx = _editTarget;
        _editTarget = null;
        if (tx == null || _pb == null) return;
        if (commit) { ApplyText(tx, e.Text); return; }
        if (_editStartEdited) ApplyText(tx, _editStart);
        else
        {
            _textEdits.Remove(tx.CharacterId);
            ApplyText(tx, _editStart, edited: false);
        }
    }

    private void ResetText(NulmText tx)
    {
        if (_pb == null || !_textEdits.ContainsKey(tx.CharacterId)) return;
        _textEdits.Remove(tx.CharacterId);
        ApplyText(tx, OriginalText(tx.CharacterId), edited: false);
    }

    private void ResetAllTexts()
    {
        if (_pb == null || _textEdits.Count == 0) return;
        _detail.CloseEdit();
        _editTarget = null;
        foreach (int ch in _textEdits.Keys.ToList())
        {
            var tx = _pb.Movie.Texts.FirstOrDefault(t => t.CharacterId == ch);
            _textEdits.Remove(ch);
            if (tx != null) ApplyText(tx, OriginalText(ch), edited: false);
        }
        RefreshTextRows();
    }

    private void ApplyText(NulmText tx, string text, bool edited = true)
    {
        if (_pb == null || !_pb.SetTextContent(tx.CharacterId, text)) return;
        if (edited) _textEdits[tx.CharacterId] = text;

        var item = _detail.Items.FirstOrDefault(i => i.Tag is NulmText t && t.CharacterId == tx.CharacterId);
        if (item != null)
        {
            item.Text = TextPreview(text);
            item.Dot = _textEdits.ContainsKey(tx.CharacterId) ? Theme.Accent : TextDot;
            _detail.Invalidate();
        }
        RefreshTextRows();

        _view.ResetAtlasCache();
        _view.Invalidate();
    }

    private static readonly Color TextDot = Color.FromArgb(150, 130, 90);

    private void RefreshTextRows()
    {
        if (_textResetRow == null) return;
        int n = _textEdits.Count;
        _textResetRow.Sub = n > 0 ? Lang.EditedCount(n) : null;
        _textResetRow.Dot = n > 0 ? Theme.Accent : VisibleDot;
        _textResetRow.Dim = n == 0;
        _detail.Invalidate();
    }

    private DarkList.Item _textResetRow;
    private static readonly object ResetAllTag = new();

    private void RefreshDetail()
    {
        var items = new List<DarkList.Item>();
        if (_pb == null) { _detail.SetItems(items); return; }

        switch (_detailTab)
        {
            case 0:
            {
                NulmSprite lastSprite = null;
                foreach (var (name, sprite, frame, isRoot) in _pb.AllLabels())
                {
                    if (sprite != lastSprite)
                    {
                        items.Add(new DarkList.Item
                        {
                            Text = isRoot ? Lang.RootSprite(sprite.CharacterId) : $"ch{sprite.CharacterId}",
                            Header = true,
                        });
                        lastSprite = sprite;
                    }
                    items.Add(new DarkList.Item
                    {
                        Text = name,
                        Sub = $"f{frame}",
                        Tag = (sprite, frame),
                        Dot = isRoot ? Theme.Accent : Color.FromArgb(90, 130, 190),
                    });
                }
                if (items.Count == 0)
                    items.Add(new DarkList.Item { Text = Lang.NoLabels, Header = true });
                break;
            }
            case 1:
            {
                items.Add(new DarkList.Item { Text = Lang.ShowMovie, Tag = -1, Dot = Theme.Accent });
                items.Add(new DarkList.Item { Text = Lang.Textures, Header = true });
                for (int i = 0; i < _pb.Atlases.Count; i++)
                {
                    var a = _pb.Atlases[i];
                    items.Add(new DarkList.Item
                    {
                        Text = $"#{i}  {Lang.AtlasSourceShort(a.Source)}",
                        Sub = $"{a.Width}×{a.Height}",
                        Tag = i,
                        Dot = AtlasDot(a),
                    });
                }
                break;
            }
            case 3:
            {
                items.AddRange(BuildOverlapItems());
                break;
            }
            default:
            {
                _textResetRow = null;
                if (_pb.Movie.Texts.Count > 0)
                {
                    _textResetRow = new DarkList.Item { Text = Lang.ResetAllText, Tag = ResetAllTag };
                    items.Add(_textResetRow);
                }
                foreach (var t in _pb.Movie.Texts)
                {
                    items.Add(new DarkList.Item
                    {
                        Text = TextPreview(CurrentText(t.CharacterId)),
                        Sub = $"ch{t.CharacterId}",
                        Tag = t,
                        Dot = _textEdits.ContainsKey(t.CharacterId) ? Theme.Accent : TextDot,
                    });
                }
                if (items.Count == 0)
                    items.Add(new DarkList.Item { Text = Lang.NoDynamicText, Header = true });
                break;
            }
        }
        DarkList.NumberHeaders(items);
        _detail.SetItems(items);
        if (_detailTab == 1) _detail.CurrentTag = _view.AtlasIndex;
        else _detail.CurrentTag = null;
        if (_detailTab == 2) RefreshTextRows();
        if (_detailTab == 3) RefreshOverlapRows();
    }


    private List<NulmPlayback.OverlapNode> _overlapTree;

    private readonly List<DarkList.Item> _overlapRows = new();
    private DarkList.Item _showAllRow;

    private static readonly object ShowAllTag = new();
    private static readonly Color VisibleDot = Color.FromArgb(120, 120, 132);
    private static readonly Color HiddenDot = Color.FromArgb(180, 90, 90);
    private static readonly Color HiddenByParentDot = Color.FromArgb(96, 62, 62);

    private bool IsOverlapHidden(NulmPlayback.OverlapNode n)
        => _pb != null && n.Keys.Count > 0 && n.Keys.All(k => _pb.HiddenItems.Contains(k));

    private List<DarkList.Item> BuildOverlapItems()
    {
        _overlapRows.Clear();
        _overlapTree ??= _pb.BuildDisplayTree();

        var items = new List<DarkList.Item>();
        _showAllRow = new DarkList.Item { Text = Lang.ShowAll, Tag = ShowAllTag };
        items.Add(_showAllRow);

        void Walk(List<NulmPlayback.OverlapNode> nodes, int level)
        {
            foreach (var n in nodes)
            {
                string sub = n.Name != null ? $"ch{n.CharacterId}" : "";
                if (n.Count > 1) sub = (sub.Length > 0 ? sub + "  " : "") + $"×{n.Count}";
                var it = new DarkList.Item
                {
                    Text = n.Name ?? $"ch{n.CharacterId}",
                    Sub = sub.Length > 0 ? sub : null,
                    Tag = n,
                    Indent = level,
                };
                items.Add(it);
                _overlapRows.Add(it);
                Walk(n.Children, level + 1);
            }
        }
        Walk(_overlapTree, 0);

        if (_overlapRows.Count == 0)
            items.Add(new DarkList.Item { Text = Lang.NoNested, Header = true });
        else if (_pb.DisplayTreeTruncated)
            items.Add(new DarkList.Item { Text = Lang.TreeTruncated, Header = true });
        return items;
    }

    private void RefreshOverlapRows()
    {
        if (_overlapTree != null && _overlapRows.Count > 0)
        {
            int i = 0;
            void Walk(List<NulmPlayback.OverlapNode> nodes, bool parentHidden)
            {
                foreach (var n in nodes)
                {
                    if (i >= _overlapRows.Count) return;
                    bool hidden = IsOverlapHidden(n);
                    var it = _overlapRows[i++];
                    it.Dot = hidden ? HiddenDot : parentHidden ? HiddenByParentDot : VisibleDot;
                    it.Dim = hidden || parentHidden;
                    Walk(n.Children, parentHidden || hidden);
                }
            }
            Walk(_overlapTree, false);
        }
        if (_showAllRow != null)
        {
            int n = _pb?.HiddenItems.Count ?? 0;
            _showAllRow.Sub = n > 0 ? Lang.HiddenCount(n) : null;
            _showAllRow.Dot = n > 0 ? Theme.Accent : VisibleDot;
            _showAllRow.Dim = n == 0;
        }
        _detail.Invalidate();
    }

    private void ToggleOverlap(NulmPlayback.OverlapNode node)
    {
        bool hidden = IsOverlapHidden(node);
        foreach (var k in node.Keys)
        {
            if (hidden) _pb.HiddenItems.Remove(k);
            else _pb.HiddenItems.Add(k);
        }
        RefreshOverlapRows();
        _view.Invalidate();
    }

    private static Color AtlasDot(AtlasImage a) => a.Source switch
    {
        AtlasSource.File => Color.FromArgb(120, 120, 132),
        AtlasSource.Text => Color.FromArgb(110, 150, 220),
        AtlasSource.SolidColor => Color.FromArgb(120, 180, 130),
        _ => Theme.Accent,
    };

    private void OnDetailActivated()
    {
        var it = _detail.SelectedItem;
        if (it?.Tag == null || _pb == null) return;

        if (_detailTab == 0 && it.Tag is ValueTuple<NulmSprite, int> lbl)
        {
            _view.AtlasIndex = -1;
            _pb.SeekLabel(lbl.Item1, lbl.Item2);
            _detail.CurrentTag = it.Tag;
            UpdateTransportUi();
            _view.Invalidate();
        }
        else if (_detailTab == 1 && it.Tag is int ai)
        {
            _view.AtlasIndex = ai;
            _detail.CurrentTag = it.Tag;
            _view.FitToWindow();
            _view.Invalidate();
        }
        else if (_detailTab == 2 && ReferenceEquals(it.Tag, ResetAllTag))
        {
            ResetAllTexts();
        }
        else if (_detailTab == 3 && it.Tag is NulmPlayback.OverlapNode node)
        {
            ToggleOverlap(node);
        }
        else if (_detailTab == 3 && ReferenceEquals(it.Tag, ShowAllTag))
        {
            _pb.HiddenItems.Clear();
            RefreshOverlapRows();
            _view.Invalidate();
        }
    }


    private int TotalFrames => Math.Max(1, _pb?.EffectiveFrameCount ?? 1);

    private void TogglePlay()
    {
        if (_pb == null) return;
        _playing = !_playing;
        _play.Text = _playing ? "❚❚" : "▶";
        _play.Checkable = false;
        _play.Checked = _playing;
        _nextTick = 0;
        if (_playing && _view.AtlasIndex >= 0) _view.AtlasIndex = -1;
    }

    private void SeekTo(int frame)
    {
        if (_pb == null) return;
        frame = Math.Clamp(frame, 0, TotalFrames - 1);
        _pb.Seek(frame);
        UpdateTransportUi();
        _view.Invalidate();
    }

    private void StepFrames(int delta)
    {
        if (_pb == null) return;
        if (delta == 1) { _pb.Step(); if (_pb.GlobalFrame >= TotalFrames) _pb.Seek(0); }
        else SeekTo(_pb.GlobalFrame + delta);
        UpdateTransportUi();
        _view.Invalidate();
    }

    private void CycleSpeed()
    {
        _speedIndex = (_speedIndex + 1) % Speeds.Length;
        _speed = Speeds[_speedIndex];
        _speedBtn.Text = _speed < 1 ? $"{_speed:0.###}x" : $"{_speed:0.0}x";
        _nextTick = 0;
    }

    private void CycleBackdrop()
    {
        _view.Backdrop = (BackdropMode)(((int)_view.Backdrop + 1) % 5);
        _bgBtn.Text = Lang.BackdropName(_view.Backdrop);
        _bgBtn.Width = FitWidth(_bgBtn, 52);
        _view.Invalidate();
    }

    private void UpdateTransportUi()
    {
        bool ok = _pb != null;
        _play.Enabled = _home.Enabled = _prev.Enabled = _next.Enabled = _seek.Enabled = ok;
        if (!ok)
        {
            _frameLabel.Text = "-- / --";
            _seek.Ticks = Array.Empty<double>();
            return;
        }
        _seeking = true;
        _seek.Maximum = TotalFrames - 1;
        _seek.Value = _pb.GlobalFrame;
        _seeking = false;
        _frameLabel.Text = $"{_pb.GlobalFrame} / {TotalFrames - 1}";
    }

    private void UpdateSeekTicks()
    {
        if (_pb == null) { _seek.Ticks = Array.Empty<double>(); return; }
        var ticks = new List<double>();
        double max = Math.Max(1, TotalFrames - 1);
        foreach (var (index, _, _) in _pb.StopFrames(_pb.RootSprite))
            ticks.Add(index / max);
        _seek.Ticks = ticks.ToArray();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMessage
    {
        public IntPtr Handle;
        public uint Msg;
        public IntPtr WParam, LParam;
        public uint Time;
        public Point Pt;
    }

    [DllImport("user32.dll")]
    private static extern bool PeekMessage(out NativeMessage msg, IntPtr hWnd, uint min, uint max, uint remove);
    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint ms);

    private void OnAppIdle(object sender, EventArgs e)
    {
        while (!_closing && _playing && _pb != null && !_seek.Dragging &&
               !PeekMessage(out _, IntPtr.Zero, 0, 0, 0))
        {
            double fps = Math.Max(1.0, _pb.Movie.FrameRate) * _speed;
            long interval = Math.Max(1, (long)(Stopwatch.Frequency / fps));
            long now = _clock.ElapsedTicks;
            if (_nextTick == 0) _nextTick = now;
            long wait = _nextTick - now;
            if (wait > 0)
            {
                if (wait > Stopwatch.Frequency / 500) Thread.Sleep(1);
                continue;
            }
            _nextTick += interval;
            if (now - _nextTick > Stopwatch.Frequency / 10) _nextTick = now;

            _pb.Step();
            if (_pb.GlobalFrame >= TotalFrames)
            {
                if (_loopBtn.Checked) _pb.Seek(0);
                else { _playing = false; _play.Text = "▶"; _play.Checked = false; }
            }

            _view.Invalidate();
            _view.Update();
            UpdateTransportUi();
            _seek.Update();
            _frameLabel.Update();
        }
    }


    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        bool shift = e.Shift, ctrl = e.Control;

        if (_detail.Editing || _files.Editing) return;

        if (_filter.Focused)
        {
            if (e.KeyCode == Keys.Down || e.KeyCode == Keys.Enter)
            {
                _files.Focus();
                if (_files.SelectedIndex < 0) _files.MoveToEnd(false);
                if (e.KeyCode == Keys.Enter) _files.Activate();
                e.Handled = e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.Escape)
            {
                _filter.Text = "";
                _view.Select();
                e.Handled = e.SuppressKeyPress = true;
            }
            return;
        }

        if ((_files.Focused || _detail.Focused) && !ctrl && e.KeyCode is
            Keys.Up or Keys.Down or Keys.PageUp or Keys.PageDown or Keys.Home or Keys.End or Keys.Enter)
            return;
        switch (e.KeyCode)
        {
            case Keys.Space: TogglePlay(); break;
            case Keys.Oemcomma: StepFrames(shift ? -10 : -1); break;
            case Keys.OemPeriod: StepFrames(shift ? 10 : 1); break;
            case Keys.Home: SeekTo(0); break;
            case Keys.End: SeekTo(TotalFrames - 1); break;
            case Keys.Up when ctrl: _files.MoveSelection(-1); break;
            case Keys.Down when ctrl: _files.MoveSelection(1); break;
            case Keys.PageUp: _files.MoveSelection(-1); break;
            case Keys.PageDown: _files.MoveSelection(1); break;
            case Keys.F:
                if (Math.Abs(_view.Zoom - _lastFitZoom) < 0.001f) _view.FitWholeView = !_view.FitWholeView;
                _view.FitToWindow();
                _lastFitZoom = _view.Zoom;
                break;
            case Keys.R: _view.ResetZoom(); break;
            case Keys.B: CycleBackdrop(); break;
            case Keys.T:
                _slotBtn.Checked = !_slotBtn.Checked;
                _view.MarkSlots = _slotBtn.Checked;
                _view.Invalidate();
                break;
            case Keys.L: _loopBtn.Checked = !_loopBtn.Checked; break;
            case Keys.S when !ctrl:
                _ignoreStopBtn.Checked = !_ignoreStopBtn.Checked;
                if (_pb != null) { _pb.IgnoreStops = _ignoreStopBtn.Checked; SeekTo(0); }
                break;
            case Keys.S when ctrl: SavePng(); break;
            case Keys.C when ctrl: CopyFrame(); break;
            case Keys.O when ctrl: PickFolder(); break;
            case Keys.A: ToggleAtlasView(); break;
            case Keys.F1 or Keys.H: ToggleHelp(); break;
            case Keys.OemOpenBrackets: _speedIndex = Math.Max(0, _speedIndex - 1); ApplySpeed(); break;
            case Keys.OemCloseBrackets: _speedIndex = Math.Min(Speeds.Length - 1, _speedIndex + 1); ApplySpeed(); break;
            case Keys.Escape:
                if (_view.ShowHelp) _view.ShowHelp = false;
                else if (_view.AtlasIndex >= 0) _view.AtlasIndex = -1;
                else _view.Select();
                _view.Invalidate();
                break;
            case Keys.F5: if (_currentPath != null) LoadNulm(_currentPath); break;
            case Keys.Delete when _detailTab == 2 && _detail.Focused &&
                                  _detail.SelectedItem?.Tag is NulmText delTx:
                ResetText(delTx);
                break;
            default: return;
        }
        e.Handled = e.SuppressKeyPress = true;
    }

    private void ApplySpeed()
    {
        _speed = Speeds[_speedIndex];
        _speedBtn.Text = _speed < 1 ? $"{_speed:0.###}x" : $"{_speed:0.0}x";
        _nextTick = 0;
    }

    private void ToggleAtlasView()
    {
        if (_pb == null || _pb.Atlases.Count == 0) return;
        _view.AtlasIndex = _view.AtlasIndex >= 0 ? -1 : 0;
        if (_view.AtlasIndex >= 0) SetDetailTab(1);
        _view.FitToWindow();
        _view.Invalidate();
    }

    private void ToggleHelp()
    {
        _view.ShowHelp = !_view.ShowHelp;
        _view.Invalidate();
    }

    private void OnDragEnter(object sender, DragEventArgs e)
    {
        e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
    }

    private void OnDragDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths || paths.Length == 0) return;
        Activate();

        string folder = paths.FirstOrDefault(Directory.Exists);
        string nulm = paths.FirstOrDefault(p => p.EndsWith(".nulm", StringComparison.OrdinalIgnoreCase)
                                             || p.EndsWith(".lm", StringComparison.OrdinalIgnoreCase)
                                             || p.EndsWith(".ddp", StringComparison.OrdinalIgnoreCase));

        if (folder != null)
        {
            ScanFolder(folder, selectFirst: nulm == null);
        }
        else if (nulm != null && (_rootFolder == null || !nulm.StartsWith(_rootFolder, StringComparison.OrdinalIgnoreCase)))
        {
            ScanFolder(FindListRoot(nulm), selectFirst: false);
        }

        if (nulm != null) LoadNulm(nulm);
        else if (folder == null)
            MessageBox.Show(this, Lang.DropNulmOrFolder, "NamcoLumenViewaaa",
                            MessageBoxButtons.OK, MessageBoxIcon.Information);
    }


    private Bitmap CurrentFrameBitmap()
    {
        if (_pb == null) return null;
        if (_view.AtlasIndex >= 0 && _view.AtlasIndex < _pb.Atlases.Count)
        {
            var a = _pb.Atlases[_view.AtlasIndex];
            var px = (uint[])a.Pixels.Clone();
            for (int i = 0; i < px.Length; i++)
            {
                uint c = px[i], al = c >> 24;
                if (al == 0 || al == 255) continue;
                px[i] = (al << 24)
                      | (Math.Min(255u, ((c >> 16) & 255) * 255 / al) << 16)
                      | (Math.Min(255u, ((c >> 8) & 255) * 255 / al) << 8)
                      | Math.Min(255u, (c & 255) * 255 / al);
            }
            return BitmapUtil.FromArgb(px, a.Width, a.Height);
        }
        return _pb.RenderToBitmap();
    }

    private void SavePng()
    {
        using var bmp = CurrentFrameBitmap();
        if (bmp == null) return;
        using var dlg = new SaveFileDialog
        {
            Filter = Lang.PngFilter,
            FileName = _view.AtlasIndex >= 0
                ? $"{Path.GetFileNameWithoutExtension(_currentPath)}_atlas{_view.AtlasIndex}.png"
                : $"{Path.GetFileNameWithoutExtension(_currentPath)}_f{_pb.GlobalFrame}.png",
        };
        if (dlg.ShowDialog(this) == DialogResult.OK)
            bmp.Save(dlg.FileName, System.Drawing.Imaging.ImageFormat.Png);
    }

    private void SaveAup2()
    {
        if (_pb == null) return;
        using var dlg = new SaveFileDialog
        {
            Filter = Lang.Aup2Filter,
            FileName = $"{Path.GetFileNameWithoutExtension(_currentPath)}.aup2",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            Cursor = Cursors.WaitCursor;
            var r = Formats.Aup2Export.Export(_pb, dlg.FileName);
            MessageBox.Show(this, Lang.Aup2Summary(r), "AUP2",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "AUP2", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            Cursor = Cursors.Default;
            UpdateTransportUi();
            _view.Invalidate();
        }
    }

    private void CopyFrame()
    {
        using var bmp = CurrentFrameBitmap();
        if (bmp == null) return;
        using var flat = new Bitmap(bmp.Width, bmp.Height);
        using (var g = Graphics.FromImage(flat))
        {
            g.Clear(Color.Black);
            g.DrawImageUnscaled(bmp, 0, 0);
        }
        Clipboard.SetImage(flat);
    }

    protected override void OnResizeEnd(EventArgs e)
    {
        base.OnResizeEnd(e);
        LayoutBottom();
    }

    private class InfoPanel : Control
    {
        public readonly List<(string key, string value)> Rows = new();

        public InfoPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Panel;
            Font = Theme.UiFontSmall;
        }

        private int RowH => Font.Height + 3;
        private int Pad => Font.Height;

        public void FitHeight() => Height = Pad + Math.Max(1, Rows.Count) * RowH + Pad / 2;

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            int pad = Pad, rowH = RowH;
            int keyW = 0;
            foreach (var (key, _) in Rows)
                keyW = Math.Max(keyW, TextRenderer.MeasureText(g, key, Font).Width);
            keyW = Math.Min(keyW + pad, Width / 2);

            int y = pad / 2;
            foreach (var (key, value) in Rows)
            {
                TextRenderer.DrawText(g, key, Font, new Rectangle(pad, y, keyW, rowH),
                    Theme.TextDim, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, value, Font,
                    new Rectangle(pad + keyW, y, Width - pad * 2 - keyW, rowH), Theme.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                y += rowH;
            }
            using var pen = new Pen(Theme.Line);
            g.DrawLine(pen, pad, Height - 1, Width - pad, Height - 1);
        }
    }
}
