using System.Globalization;
using NamcoLumenViewaaa.Formats;

namespace NamcoLumenViewaaa.UI;

/// <summary>
/// 画面に出す文字。日本語と英語を持ち、いつでも切り替えられる。
/// 既定は Windows の表示言語 (日本語なら日本語、それ以外は英語)。
///
/// 切り替えると <see cref="Changed"/> が飛ぶので、受け取った側は文字を貼り直す。
/// Formats/ は NijiiroSim からそのまま持ってきているので触らない —
/// アトラスの出自だけこちらで言い換える (例外メッセージは日本語のまま出る)。
/// </summary>
public static class Lang
{
    /// <summary>日本語表示か。</summary>
    public static bool Ja { get; private set; } =
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ja";

    public static event EventHandler Changed;

    public static void Toggle()
    {
        Ja = !Ja;
        Changed?.Invoke(null, EventArgs.Empty);
    }

    private static string T(string ja, string en) => Ja ? ja : en;

    // ---------------- 上のボタン ----------------

    public static string BtnFolder => T("フォルダ", "Folder");
    public static string BtnBg => T("背景", "BG");
    public static string BtnStage => T("枠", "Stage");
    public static string BtnSlots => T("差し込み枠", "Slots");
    /// <summary>押すと切り替わる先を出す (日本語表示なら "EN")。</summary>
    public static string BtnLang => T("EN", "日本語");

    public static string TipFolder =>
        T("フォルダを開いて中の .nulm を一覧にする (Ctrl+O)",
          "Open a folder and list the .nulm files inside it (Ctrl+O)");
    public static string TipBg => T("背景を切り替える (B)", "Cycle the backdrop (B)");
    public static string TipStage => T("ステージ枠 (0,0,W,H) の表示", "Show the stage frame (0,0,W,H)");
    public static string TipSlots =>
        T("ゲームが実行時に絵を描き込む枠 (3D どん等) を目印で示す。",
          "Mark the areas the game draws into at run time (3D Don and friends).");
    public static string TipPng => T("いま表示しているフレームを保存 (Ctrl+S)", "Save the frame on screen (Ctrl+S)");
    public static string TipHelp => T("キー操作の一覧 (F1)", "Key reference (F1)");
    public static string TipLang => T("表示言語を英語にする", "Switch the interface to Japanese");

    // ---------------- 下の再生バー ----------------

    public static string BtnLoop => T("ループ", "Loop");
    public static string BtnIgnoreStop => T("stop無視", "No stop");

    public static string TipPlay => T("再生 / 一時停止 (スペース)", "Play / pause (Space)");
    public static string TipHome => T("先頭へ (Home)", "Go to the first frame (Home)");
    public static string TipPrev => T("1 フレーム戻る ( , 、Shift で 10)", "Back one frame ( , — Shift for 10)");
    public static string TipNext => T("1 フレーム進む ( . 、Shift で 10)", "Forward one frame ( . — Shift for 10)");
    public static string TipSpeed => T("再生速度 ( [ と ] でも変更 )", "Playback speed ( [ and ] too )");
    public static string TipLoop => T("最後まで行ったら先頭に戻る (L)", "Jump back to the start at the end (L)");
    public static string TipIgnoreStop =>
        T("stop() を無視して全部のスプライトを動かす (S)",
          "Ignore stop() and keep every sprite moving (S)");

    // ---------------- 左の一覧 ----------------

    public static string FilterPlaceholder => T("絞り込み", "Filter");
    public static string NoFolder => T("フォルダ未選択", "No folder");
    public static string DirRoot => T("(直下)", "(top level)");

    public static string FileCount(int shown, int total, string folder) =>
        T($"{shown} / {total} 件   {folder}", $"{shown} / {total}   {folder}");

    // ---------------- 見出し ----------------

    public static string DropPrompt => T("ファイルをドロップしてください", "Drop a file here");
    public static string LoadFailedShort => T("読み込み失敗", "could not load");

    // ---------------- 右上の情報 ----------------

    public static string InfoStage => T("ステージ", "Stage");
    public static string InfoView => T("可動域", "View");
    public static string InfoFrames => T("フレーム", "Frames");
    public static string InfoSprites => T("スプライト", "Sprites");
    public static string InfoShapes => T("シェイプ", "Shapes");
    public static string InfoAtlases => T("アトラス", "Atlases");
    public static string InfoTexts => T("文字", "Texts");
    public static string InfoSlots => T("差し込み枠", "Slots");

    public static string InfoRootFrames(int n) => T($"(ルート {n})", $"(root {n})");
    public static string InfoRootSprite(int ch) => T($"(ルート ch{ch})", $"(root ch{ch})");
    public static string InfoFromFile(int n) => T($"(素材 {n})", $"(from file {n})");

    // ---------------- 右の一覧 ----------------

    public static string TabState => T("状態", "State");
    public static string TabAtlas => T("アトラス", "Atlas");
    public static string TabText => T("文字", "Text");
    public static string TabOverlap => T("レイヤー", "Overlap");

    public static string TipTabOverlap =>
        T("スプライトの入れ子。クリック / Enter でその部品を表示 / 非表示にする。",
          "The sprite hierarchy. Click or press Enter to show / hide a part.");

    public static string RootSprite(int ch) => T($"ルート  ch{ch}", $"root  ch{ch}");
    public static string NoLabels => T("ラベルなし", "No labels");
    public static string ShowMovie => T("ムービーを見る", "Show the movie");
    public static string Textures => T("テクスチャ", "Textures");
    public static string EmptyText => T("(空)", "(empty)");
    public static string NoDynamicText => T("ダイナミックテキストなし", "No dynamic text");

    public static string ShowAll => T("全部表示", "Show all");
    public static string HiddenCount(int n) => T($"非表示 {n}", $"{n} hidden");
    public static string NoNested => T("入れ子のスプライトなし", "No nested sprites");
    public static string TreeTruncated =>
        T("この下にもまだ入れ子がある (一覧はここまで)",
          "The nesting goes on below this (the list stops here)");

    // ---------------- 文字の書き換え ----------------

    public static string ResetAllText => T("文字を全部元に戻す", "Reset every text");
    public static string EditedCount(int n) => T($"書き換え {n}", $"{n} edited");
    public static string TipTabText =>
        T("ダイナミックテキスト。行をダブルクリック/Enterするとその行の中で書き換えられる。",
          "Dynamic text. Double click a row / press Enter to rewrite it right there in the list.");

    /// <summary>アトラスの出自 (一覧の狭い欄用)。AtlasImage.SourceShort の言い換え。</summary>
    public static string AtlasSourceShort(AtlasSource src) => src switch
    {
        AtlasSource.File => T("素材", "asset"),
        AtlasSource.Text => T("文字", "text"),
        AtlasSource.SolidColor => T("単色", "solid"),
        _ => T("差し込み枠", "slot"),
    };

    /// <summary>アトラスの出自 (左下の表示用)。AtlasImage.SourceLabel の言い換え。</summary>
    public static string AtlasSourceLabel(AtlasSource src, int layer) => src switch
    {
        AtlasSource.File => layer >= 0
            ? T($"素材 (.nutexb レイヤー {layer})", $"asset (.nutexb layer {layer})")
            : T("素材 (.nutexb)", "asset (.nutexb)"),
        AtlasSource.Text => T("文字 — このソフトが描いたもの", "text — drawn by this viewer"),
        AtlasSource.SolidColor => T("単色 — このソフトがカラーテーブルから作ったもの",
                                    "solid — built by this viewer from the colour table"),
        _ => T("差し込み枠 — このソフトが作ったプレースホルダ",
               "slot — a placeholder built by this viewer"),
    };

    // ---------------- 描画面 ----------------

    public static string AtlasOverlay(int index, string kind, float zoom) =>
        T($"アトラス #{index}{kind}   {zoom * 100:0}%   (A / Esc でムービーを見る)",
          $"Atlas #{index}{kind}   {zoom * 100:0}%   (A / Esc to show the movie)");

    public static string FitOverlay(float zoom, bool wholeView) =>
        T($"{zoom * 100:0}%   {(wholeView ? "可動域全体" : "ステージ")}  (F で切り替え)",
          $"{zoom * 100:0}%   {(wholeView ? "whole view" : "stage")}  (F to switch)");

    public static string SlotLabel(int ch) => T($"差し込み枠  ch{ch}", $"slot  ch{ch}");

    public static string LoadFailed => T("読み込めませんでした", "Could not load it");
    public static string DropHereBig => T(".nulm / .lm をここにドロップ", "Drop a .nulm / .lm here");
    public static string DropHereSmall =>
        T("同じ名前の .nutexb (Wii U 版は .nut) が隣にあることが必要です",
          "A .nutexb (.nut for the Wii U ones) with the same name has to sit next to it");

    // ---------------- キー操作の一覧 ----------------

    public static string HelpTitle => T("キー操作", "Keys");

    public static (string key, string desc)[] HelpKeys => Ja ? HelpJa : HelpEn;

    private static readonly (string, string)[] HelpJa =
    {
        ("ドロップ", ".nulm / .lm / フォルダを読み込む"),
        ("ホイール", "カーソル位置を中心にズーム"),
        ("ドラッグ", "移動"),
        ("ダブルクリック / F", "画面に合わせる"),
        ("R", "等倍 (100%)"),
        ("スペース", "再生 / 一時停止"),
        (", .", "1 フレーム送り (Shift で 10)"),
        ("Home / End", "先頭 / 末尾へ"),
        ("[ ]", "再生速度"),
        ("L", "ループ切り替え"),
        ("S", "stop() を無視して全部動かす"),
        ("A", "アトラス (テクスチャ) 表示"),
        ("T", "差し込み枠 (ゲームが絵を描き込む場所) の目印"),
        ("B", "背景を切り替え"),
        ("PageUp / PageDown", "前後のファイル"),
        ("一覧で ↑ ↓ / Enter", "選択を動かす / 開く (Tab で一覧へ)"),
        ("一覧で ← →", "見出しを畳む / 開く (Ctrl 付きで全部、▼ をクリックでも)"),
        ("文字タブでダブルクリック", "その行の中で書き換え (Enter でも)"),
        ("書き換え中の Enter / Esc", "確定 / 取り消し (Shift+Enter で改行、Delete で 1 行を元に戻す)"),
        ("Ctrl+S / Ctrl+C", "PNG 保存 / クリップボードへ"),
        ("Ctrl+O", "フォルダを開く"),
        ("F5", "読み直し"),
        ("F1 / H / Esc", "この一覧を閉じる"),
    };

    private static readonly (string, string)[] HelpEn =
    {
        ("Drop", "Load a .nulm / .lm / a folder"),
        ("Wheel", "Zoom around the cursor"),
        ("Drag", "Pan"),
        ("Double click / F", "Fit to the window"),
        ("R", "100% (1 movie pixel = 1 screen pixel)"),
        ("Space", "Play / pause"),
        (", .", "Step one frame (Shift for 10)"),
        ("Home / End", "First / last frame"),
        ("[ ]", "Playback speed"),
        ("L", "Toggle looping"),
        ("S", "Ignore stop() and move everything"),
        ("A", "Show the atlas (texture)"),
        ("T", "Mark the slots the game draws into"),
        ("B", "Cycle the backdrop"),
        ("PageUp / PageDown", "Previous / next file"),
        ("↑ ↓ / Enter in a list", "Move the cursor / open it (Tab focuses a list)"),
        ("← → in a list", "Collapse / expand a header (Ctrl for all)"),
        ("Double click in the Text tab", "Rewrite that row in place (Enter too)"),
        ("Enter / Esc while rewriting", "Commit / cancel (Shift+Enter adds a line, Delete resets a row)"),
        ("Ctrl+S / Ctrl+C", "Save a PNG / copy to the clipboard"),
        ("Ctrl+O", "Open a folder"),
        ("F5", "Reload"),
        ("F1 / H / Esc", "Close this list"),
    };

    // ---------------- 背景 ----------------

    public static string BackdropName(BackdropMode mode) => mode switch
    {
        BackdropMode.Checker => T("市松", "Checker"),
        BackdropMode.Black => T("黒", "Black"),
        BackdropMode.Gray => T("灰", "Gray"),
        BackdropMode.White => T("白", "White"),
        _ => T("マゼンタ", "Magenta"),
    };

    // ---------------- ダイアログ ----------------

    public static string PickFolderTitle =>
        T(".nulm / .lm のあるフォルダを選んでください", "Choose a folder that holds .nulm / .lm files");
    public static string PngFilter => T("PNG 画像|*.png", "PNG image|*.png");
    public static string DropNulmOrFolder =>
        T(".nulm / .lm ファイルかフォルダをドロップしてください。", "Drop a .nulm / .lm file or a folder.");
    public static string UnknownError => T("不明なエラー", "Unknown error");
}
