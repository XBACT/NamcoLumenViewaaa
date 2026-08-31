using System;
using System.Drawing.Imaging;
using System.Globalization;
using System.Text;

namespace NamcoLumenViewaaa.Formats;

public class Aup2ExportResult
{
    public int Objects, Images, Layers, Frames;
    public int ShearFrames, TintSegments, MaskSkips;
    public string Aup2Path, AssetDir;
}

public static class Aup2Export
{
    private const int MaxFrames = 3600;
    private const float MaxUpscale = 4f;
    private const float MaxPixels = 16_000_000f;

    private class Sample
    {
        public float X, Y, Rot, Zoom, Aspect, Opacity;
        public bool Flip, Additive, Shear;
    }

    private class Segment
    {
        public string Key;
        public int Start;
        public List<Sample> Samples = new();
        public NulmShape Shape;
        public NulmPlayback Owner;
        public double OrderSum;
        public bool Additive, Flip, Tint;
        public int Layer;
        public int End => Start + Samples.Count - 1;
        public double AvgOrder => OrderSum / Samples.Count;
    }

    public static Aup2ExportResult Export(NulmPlayback pb, string aup2Path)
    {
        var res = new Aup2ExportResult { Aup2Path = aup2Path };
        var movie = pb.Movie;
        int restore = pb.GlobalFrame;
        int n = Math.Clamp(pb.EffectiveFrameCount, 1, MaxFrames);
        res.Frames = n;

        var segments = new List<Segment>();
        var open = new Dictionary<string, Segment>();
        var maxScale = new Dictionary<NulmShape, float>();
        var calls = new List<NulmPlayback.DrawCall>();

        try
        {
            pb.Seek(0);
            for (int f = 0; f < n; f++)
            {
                calls.Clear();
                res.MaskSkips += pb.CollectDrawCalls(calls);
                for (int i = 0; i < calls.Count; i++)
                {
                    var dc = calls[i];
                    var b = dc.Owner.ShapeBounds(dc.Shape);
                    if (b == null) continue;
                    var s = Decompose(dc, b, movie);
                    if (!open.TryGetValue(dc.Key, out var seg) || seg.End != f - 1 ||
                        seg.Shape != dc.Shape || seg.Flip != s.Flip || seg.Additive != s.Additive)
                    {
                        seg = new Segment
                        {
                            Key = dc.Key, Start = f, Shape = dc.Shape, Owner = dc.Owner,
                            Flip = s.Flip, Additive = s.Additive,
                        };
                        segments.Add(seg);
                        open[dc.Key] = seg;
                    }
                    seg.Samples.Add(s);
                    seg.OrderSum += i;
                    if (s.Shear) res.ShearFrames++;
                    if (dc.MR < 0.95f || dc.MR > 1.05f || dc.MG < 0.95f || dc.MG > 1.05f ||
                        dc.MB < 0.95f || dc.MB > 1.05f)
                        seg.Tint = true;
                    float sc = Math.Max(Math.Abs(s.Zoom), Math.Abs(s.Zoom) * (100f + Math.Min(0f, s.Aspect)) / 100f) / 100f;
                    if (!maxScale.TryGetValue(dc.Shape, out var prev) || sc > prev)
                        maxScale[dc.Shape] = sc;
                }
                if (f < n - 1)
                {
                    pb.Root.Stopped = false;
                    pb.Step();
                }
            }
        }
        finally
        {
            pb.Seek(restore);
        }

        res.TintSegments = segments.Count(sg => sg.Tint);
        foreach (var seg in segments)
            UnwrapRotation(seg.Samples);

        AssignLayers(segments, res);

        string assetDir = Path.Combine(
            Path.GetDirectoryName(Path.GetFullPath(aup2Path)) ?? ".",
            Path.GetFileNameWithoutExtension(aup2Path) + "_img");
        Directory.CreateDirectory(assetDir);
        res.AssetDir = assetDir;

        var shapeFiles = new Dictionary<NulmShape, (string path, float scale)>();
        foreach (var seg in segments)
        {
            if (shapeFiles.ContainsKey(seg.Shape)) continue;
            var b = seg.Owner.ShapeBounds(seg.Shape);
            float sc = Math.Clamp(maxScale.GetValueOrDefault(seg.Shape, 1f), 1f, MaxUpscale);
            float w = Math.Max(1f, b[2] - b[0]), h = Math.Max(1f, b[3] - b[1]);
            if (w * sc * h * sc > MaxPixels)
                sc = MathF.Sqrt(MaxPixels / (w * h));
            using var bmp = seg.Owner.RenderShapeBitmap(seg.Shape, sc);
            if (bmp == null) continue;
            string file = Path.Combine(assetDir, $"img{shapeFiles.Count:000}_ch{seg.Shape.CharacterId}.png");
            bmp.Save(file, ImageFormat.Png);
            shapeFiles[seg.Shape] = (file, sc);
        }
        res.Images = shapeFiles.Count;

        var sb = new StringBuilder(1 << 16);
        WriteHeader(sb, movie, Path.GetFullPath(aup2Path), n);

        int objIndex = 0;
        foreach (var seg in segments.OrderBy(sg => sg.Layer).ThenBy(sg => sg.Start))
        {
            if (!shapeFiles.TryGetValue(seg.Shape, out var img)) continue;
            WriteObject(sb, seg, img.path, img.scale, objIndex);
            objIndex++;
        }
        res.Objects = objIndex;

        File.WriteAllText(aup2Path, sb.ToString(), new UTF8Encoding(false));
        return res;
    }

    private static Sample Decompose(NulmPlayback.DrawCall dc, float[] bounds, NulmMovie movie)
    {
        var m = dc.M;
        float a = m[0], b = m[1], c = m[2], d = m[3];
        float cx = (bounds[0] + bounds[2]) / 2f, cy = (bounds[1] + bounds[3]) / 2f;
        float px = a * cx + c * cy + m[4];
        float py = b * cx + d * cy + m[5];
        float sx = MathF.Sqrt(a * a + b * b);
        float det = a * d - b * c;
        float sy = sx > 1e-6f ? det / sx : d;
        float rot = sx > 1e-6f ? MathF.Atan2(b, a) * 180f / MathF.PI : 0f;
        bool flip = sy < 0;
        float asy = Math.Abs(sy);
        float zoom, aspect;
        if (sx >= asy)
        {
            zoom = sx * 100f;
            aspect = sx > 1e-6f ? asy / sx * 100f - 100f : 0f;
        }
        else
        {
            zoom = asy * 100f;
            aspect = 100f - sx / asy * 100f;
        }
        float len2 = MathF.Sqrt(c * c + d * d);
        bool shear = sx > 1e-4f && len2 > 1e-4f &&
                     Math.Abs(a * c + b * d) / (sx * len2) > 0.02f;
        return new Sample
        {
            X = px - movie.Width / 2f,
            Y = py - movie.Height / 2f,
            Rot = rot,
            Zoom = zoom,
            Aspect = Math.Clamp(aspect, -100f, 100f),
            Opacity = (1f - dc.A) * 100f,
            Flip = flip,
            Additive = dc.Additive,
            Shear = shear,
        };
    }

    private static void UnwrapRotation(List<Sample> samples)
    {
        for (int i = 1; i < samples.Count; i++)
        {
            float prev = samples[i - 1].Rot;
            float r = samples[i].Rot;
            while (r - prev > 180f) r -= 360f;
            while (r - prev < -180f) r += 360f;
            samples[i].Rot = r;
        }
    }

    private static void AssignLayers(List<Segment> segments, Aup2ExportResult res)
    {
        var ordered = segments.OrderBy(s => s.AvgOrder).ThenBy(s => s.Start).ToList();
        var layers = new List<List<Segment>>();
        var keyLayer = new Dictionary<string, int>();
        foreach (var seg in ordered)
        {
            int min = 0;
            foreach (var other in ordered)
            {
                if (other == seg) break;
                if (other.Start <= seg.End && seg.Start <= other.End)
                    min = Math.Max(min, other.Layer + 1);
            }
            bool Free(int l) => l >= layers.Count ||
                !layers[l].Any(o => o.Start <= seg.End && seg.Start <= o.End);
            int layer;
            if (keyLayer.TryGetValue(seg.Key, out int prev) && prev >= min && Free(prev))
                layer = prev;
            else
            {
                layer = min;
                while (!Free(layer)) layer++;
            }
            while (layers.Count <= layer) layers.Add(new List<Segment>());
            seg.Layer = layer;
            layers[layer].Add(seg);
            keyLayer[seg.Key] = layer;
        }
        res.Layers = layers.Count(l => l.Count > 0);
    }

    private static void WriteHeader(StringBuilder sb, NulmMovie movie, string fullPath, int frames)
    {
        int w = Math.Max(2, (int)MathF.Round(movie.Width));
        int h = Math.Max(2, (int)MathF.Round(movie.Height));
        float fps = movie.FrameRate > 0 ? movie.FrameRate : 60f;
        int rate, scale;
        if (Math.Abs(fps - MathF.Round(fps)) < 0.01f)
        {
            rate = (int)MathF.Round(fps);
            scale = 1;
        }
        else
        {
            rate = (int)MathF.Round(fps * 1000f);
            scale = 1000;
        }
        Line(sb, "[project]");
        Line(sb, "version=2010301");
        Line(sb, "file=" + fullPath);
        Line(sb, "display.scene=0");
        Line(sb, "preview.scene=0");
        Line(sb, "[scene.0]");
        Line(sb, "scene=0");
        Line(sb, "name=");
        Line(sb, "video.width=" + w);
        Line(sb, "video.height=" + h);
        Line(sb, "video.rate=" + rate);
        Line(sb, "video.scale=" + scale);
        Line(sb, "audio.rate=44100");
        Line(sb, "cursor.frame=0");
        Line(sb, "cursor.layer=1");
        Line(sb, "preview.frame=0");
        Line(sb, "display.frame=0");
        Line(sb, "display.layer=0");
        Line(sb, "display.zoom=10000");
        Line(sb, "display.order=0");
        Line(sb, "display.camera=");
        Line(sb, "display.grid.x=16,-16");
        Line(sb, "display.grid.y=16,-16");
        Line(sb, "display.grid.width=200");
        Line(sb, "display.grid.height=200");
        Line(sb, "display.grid.step=200.000000");
        Line(sb, "display.grid.range=10000.000000");
        Line(sb, "display.tempo.bpm=120.000000");
        Line(sb, "display.tempo.beat=4");
        Line(sb, "display.tempo.start=0.000000");
        Line(sb, "display.tempo.offset=0.000000");
    }

    private static void WriteObject(StringBuilder sb, Segment seg, string imgPath, float imgScale, int index)
    {
        int count = seg.Samples.Count;
        var keep = new SortedSet<int> { 0, count - 1 };
        float[] xs = new float[count], ys = new float[count], rots = new float[count],
                zooms = new float[count], aspects = new float[count], ops = new float[count];
        for (int i = 0; i < count; i++)
        {
            var s = seg.Samples[i];
            xs[i] = s.X;
            ys[i] = s.Y;
            rots[i] = s.Rot;
            zooms[i] = s.Zoom / imgScale;
            aspects[i] = s.Aspect;
            ops[i] = s.Opacity;
        }
        SmoothJitter(xs, 2f);
        SmoothJitter(ys, 2f);
        SmoothJitter(rots, 2f);
        SmoothJitter(zooms, 1f);
        SmoothJitter(aspects, 1f);
        SmoothJitter(ops, 4f);
        AddBreaks(xs, 0.25f, keep);
        AddBreaks(ys, 0.25f, keep);
        AddBreaks(rots, 0.25f, keep);
        AddBreaks(zooms, 0.25f, keep);
        AddBreaks(aspects, 0.25f, keep);
        AddBreaks(ops, 0.5f, keep);
        var keys = keep.ToList();

        Line(sb, $"[{index}]");
        Line(sb, "layer=" + seg.Layer);
        Line(sb, count == 1
            ? $"frame={seg.Start},{seg.Start}"
            : "frame=" + string.Join(",", keys.Select(i => seg.Start + i)));

        int fx = 0;
        Line(sb, $"[{index}.{fx++}]");
        Line(sb, "effect.name=画像ファイル");
        Line(sb, "effect.disable=0");
        Line(sb, "ファイル=" + imgPath);
        Line(sb, "表示番号=0,0,再生範囲,0");
        Line(sb, "再生速度=100.00");
        Line(sb, "ループ再生=0");
        Line(sb, "連番ファイル=0");

        if (seg.Flip)
        {
            Line(sb, $"[{index}.{fx++}]");
            Line(sb, "effect.name=反転");
            Line(sb, "上下反転=1");
            Line(sb, "左右反転=0");
            Line(sb, "輝度反転=0");
            Line(sb, "色相反転=0");
            Line(sb, "透明度反転=0");
        }

        Line(sb, $"[{index}.{fx}]");
        Line(sb, "effect.name=標準描画");
        Line(sb, "X=" + Anim(xs, keys, "0.00", 0.005f));
        Line(sb, "Y=" + Anim(ys, keys, "0.00", 0.005f));
        Line(sb, "Z=0.00");
        Line(sb, "Group=1");
        Line(sb, "中心X=0.00");
        Line(sb, "中心Y=0.00");
        Line(sb, "中心Z=0.00");
        Line(sb, "Group3=1");
        Line(sb, "X軸回転=0.00");
        Line(sb, "Y軸回転=0.00");
        Line(sb, "Z軸回転=" + Anim(rots, keys, "0.00", 0.005f));
        Line(sb, "Group2=1");
        Line(sb, "拡大率=" + Anim(zooms, keys, "0.000", 0.0005f));
        Line(sb, "縦横比=" + Anim(aspects, keys, "0.000", 0.0005f));
        Line(sb, "透明度=" + Anim(ops, keys, "0.00", 0.005f));
        Line(sb, "合成モード=" + (seg.Additive ? "加算" : "通常"));
    }

    private static void SmoothJitter(float[] v, float cap)
    {
        int count = v.Length;
        if (count < 3) return;
        for (int pass = 0; pass < 2; pass++)
        {
            float prev = v[0];
            for (int i = 1; i < count - 1; i++)
            {
                float corr = (prev - 2f * v[i] + v[i + 1]) / 4f;
                prev = v[i];
                if (Math.Abs(corr) <= cap) v[i] += corr;
            }
        }
    }

    private static void AddBreaks(float[] v, float eps, SortedSet<int> keep)
    {
        int count = v.Length;
        if (count < 3) return;
        bool constant = true;
        for (int i = 1; i < count && constant; i++)
            if (Math.Abs(v[i] - v[0]) > eps) constant = false;
        if (constant) return;

        int k = 0;
        for (int j = 2; j < count; j++)
        {
            bool ok = true;
            for (int i = k + 1; i < j; i++)
            {
                float t = (float)(i - k) / (j - k);
                if (Math.Abs(v[k] + (v[j] - v[k]) * t - v[i]) > eps)
                {
                    ok = false;
                    break;
                }
            }
            if (!ok)
            {
                keep.Add(j - 1);
                k = j - 1;
            }
        }
    }

    private static string Anim(float[] v, List<int> keys, string fmt, float eps)
    {
        string F(float x) => x.ToString(fmt, CultureInfo.InvariantCulture);
        if (keys.Count < 2) return F(v[0]);
        bool constant = true;
        foreach (int i in keys)
            if (Math.Abs(v[i] - v[keys[0]]) > eps)
            {
                constant = false;
                break;
            }
        if (constant) return F(v[keys[0]]);
        return string.Join(",", keys.Select(i => F(v[i]))) + ",直線移動,0";
    }

    private static void Line(StringBuilder sb, string s) => sb.Append(s).Append("\r\n");
}
