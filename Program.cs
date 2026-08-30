/// <summary>
/// NamcoLumenViewaaa
/// Copyright (C) 2026  XBACT
/// 
/// This program is free software: you can redistribute it and/or modify
/// it under the terms of the GNU General Public License as published by
/// the Free Software Foundation, either version 3 of the License, or
/// (at your option) any later version.
/// 
/// This program is distributed in the hope that it will be useful,
/// but WITHOUT ANY WARRANTY; without even the implied warranty of
/// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
/// GNU General Public License for more details.
/// 
/// You should have received a copy of the GNU General Public License
/// along with this program.  If not, see <http://www.gnu.org/licenses/>.
/// </summary>

using System.Windows.Forms;

namespace NamcoLumenViewaaa;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length >= 2 && args[0] == "--check") { Check(args[1], args.Length > 2 ? args[2] : null); return; }
        if (args.Length >= 3 && args[0] == "--uv") { Uv(args[1], args[2]); return; }
        if (args.Length >= 3 && args[0] == "--png") { Png(args[1], args[2], args.Length > 3 ? int.Parse(args[3]) : 0); return; }

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        Application.ThreadException += (_, e) => ShowError(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ShowError(e.ExceptionObject as Exception);

        Application.Run(new UI.MainForm(args.Length > 0 ? args[0] : null));
    }

    private static void Check(string folder, string outPath)
    {
        var lines = new List<string>();
        int ok = 0, ng = 0;
        foreach (var path in Directory.EnumerateFiles(folder, "*.nulm", SearchOption.AllDirectories)
                                      .Concat(Directory.EnumerateFiles(folder, "*.lm", SearchOption.AllDirectories))
                                      .Concat(Directory.EnumerateFiles(folder, "*.ddp", SearchOption.AllDirectories)
                                                       .SelectMany(ExpandDdp))
                                      .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            string rel = Path.GetRelativePath(folder, path);
            try
            {
                using var pb = new Formats.NulmPlayback(path, measureView: true);
                pb.MarkPlaceholders = true;
                using var bmp = pb.RenderToBitmap();
                ok++;
                string slots = string.Join(",", pb.Placeholders
                    .Select(s => s.name != null ? $"{s.name}(ch{s.characterId})" : $"ch{s.characterId}")
                    .Distinct());
                string tables = string.Join(",", pb.StateTableSprites.Select(sp => "ch" + sp.CharacterId));
                lines.Add($"OK   {rel}\t{pb.Movie.Width:0}x{pb.Movie.Height:0}\t{pb.EffectiveFrameCount}f" +
                          $"\tatlas={pb.Atlases.Count}\tview={bmp.Width}x{bmp.Height}" +
                          $"\t差し込み枠=[{slots}]\t状態表=[{tables}]");
            }
            catch (Exception ex)
            {
                ng++;
                lines.Add($"NG   {rel}\t{ex.GetType().Name}: {ex.Message}");
            }
        }
        lines.Add($"---- OK {ok} / NG {ng} ----");
        string text = string.Join(Environment.NewLine, lines);
        if (outPath != null) File.WriteAllText(outPath, text);
        else MessageBox.Show(text.Length > 4000 ? text[^4000..] : text, "NamcoLumenViewaaa --check");
    }

    private static IEnumerable<string> ExpandDdp(string path)
    {
        try { return Formats.DdpFile.Load(path).Entries.Select(e => path + "::" + e.Name).ToList(); }
        catch { return new[] { path }; }
    }

    private static void Png(string path, string outPath, int frame)
    {
        using var pb = new Formats.NulmPlayback(path, measureView: true) { IgnoreStops = true };
        pb.Seek(frame);
        using var bmp = pb.RenderToBitmap();
        bmp.Save(outPath, System.Drawing.Imaging.ImageFormat.Png);
    }

    private static void Uv(string path, string outPath)
    {
        using var pb = new Formats.NulmPlayback(path, measureView: false);
        var sb = new System.Text.StringBuilder();
        foreach (var sh in pb.Movie.Shapes)
            foreach (var g in sh.Graphics)
            {
                if (g.Verts.Length == 0 || g.AtlasId < 0 || g.AtlasId >= pb.Atlases.Count) continue;
                var a = pb.Atlases[g.AtlasId];
                float su = g.UvNormalized ? a.Width : 1, sv = g.UvNormalized ? a.Height : 1;
                float u0 = g.Verts.Min(v => v[2]) * su, u1 = g.Verts.Max(v => v[2]) * su;
                float v0 = g.Verts.Min(v => v[3]) * sv, v1 = g.Verts.Max(v => v[3]) * sv;
                int x0 = (int)MathF.Floor(u0), x1 = (int)MathF.Ceiling(u1);
                int y0 = (int)MathF.Floor(v0), y1 = (int)MathF.Ceiling(v1);
                long ca = 0, cr = 0, cg = 0, cb = 0, n = 0;
                var distinct = new HashSet<uint>();
                for (int y = Math.Max(0, y0); y < Math.Min(a.Height, Math.Max(y0 + 1, y1)); y++)
                    for (int x = Math.Max(0, x0); x < Math.Min(a.Width, Math.Max(x0 + 1, x1)); x++)
                    {
                        uint c = a.Pixels[y * a.Width + x];
                        distinct.Add(c);
                        ca += c >> 24; cr += (c >> 16) & 255; cg += (c >> 8) & 255; cb += c & 255; n++;
                    }
                sb.AppendLine($"ch{sh.CharacterId} atlas{g.AtlasId} uv=[{u0:F1},{v0:F1}..{u1:F1},{v1:F1}] " +
                              $"({x1 - x0}x{y1 - y0} texel, 色数{distinct.Count}) " +
                              (n > 0 ? $"平均 A{ca / n} R{cr / n} G{cg / n} B{cb / n}" : "範囲外"));
            }
        File.WriteAllText(outPath, sb.ToString());
    }

    private static void ShowError(Exception ex)
    {
        MessageBox.Show(ex?.ToString() ?? UI.Lang.UnknownError, "NamcoLumenViewaaa",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
}
