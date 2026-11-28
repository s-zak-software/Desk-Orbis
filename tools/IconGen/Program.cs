using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace IconGen;

/// <summary>
/// Desk-Orbis のアイコンを WPF のベクター描画で生成する。
/// デザイン: 中心のハブ ＋ 軌道の輪 ＋ 1時半方向の衛星（第1リングを表す）。
/// </summary>
internal static class Program
{
    private static readonly int[] AppSizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };

    // 配色（メニューのアクセントカラーと揃える）
    private static readonly Color Accent = Color.FromRgb(0x5A, 0xB0, 0xFF);
    private static readonly Color AccentLight = Color.FromRgb(0xC4, 0xE3, 0xFF);
    private static readonly Color AccentDeep = Color.FromRgb(0x2F, 0x6F, 0xDB);
    private static readonly Color TileTop = Color.FromRgb(0x2B, 0x31, 0x40);
    private static readonly Color TileBottom = Color.FromRgb(0x13, 0x16, 0x1D);

    private const double SatelliteAngle = 45; // 0°=12時、時計回り

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length < 1)
        {
            Console.Error.WriteLine("usage: IconGen <outDir> [preview.png]");
            return 1;
        }

        var outDir = args[0];
        Directory.CreateDirectory(outDir);

        WriteIco(Path.Combine(outDir, "DeskOrbis.ico"), AppSizes, size => Render(size, tile: true));
        Console.WriteLine($"written: {outDir}");

        if (args.Length >= 2)
        {
            SavePng(RenderPreview(), args[1]);
            Console.WriteLine($"preview: {args[1]}");
        }
        return 0;
    }

    // =====================================================================
    // 描画
    // =====================================================================

    /// <param name="tile">true: 角丸タイル付き（アプリ・通知領域とも現在はこちらを使用）、false: タイルなしの記号のみ</param>
    private static BitmapSource Render(int size, bool tile)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
            Draw(dc, size, tile);

        var bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        bmp.Freeze();
        return bmp;
    }

    private static void Draw(DrawingContext dc, double s, bool tile)
    {
        double c = s / 2;
        // 通知領域用はタイルが無い分、記号を大きく描く
        double k = tile ? 1.0 : 1.45;
        bool small = s < 32;

        if (tile)
        {
            var bg = new LinearGradientBrush(TileTop, TileBottom, 90);
            var edge = new Pen(new SolidColorBrush(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF)), Math.Max(1, s * 0.008));
            double m = s * 0.035;
            dc.DrawRoundedRectangle(bg, edge, new Rect(m, m, s - m * 2, s - m * 2), s * 0.22, s * 0.22);

            // ハブの後ろのほのかな光
            var glow = new RadialGradientBrush(Color.FromArgb(0x70, Accent.R, Accent.G, Accent.B), Color.FromArgb(0, Accent.R, Accent.G, Accent.B));
            dc.DrawEllipse(glow, null, new Point(c, c), s * 0.34, s * 0.34);
        }

        double ringR = s * 0.30 * k;
        double stroke = Math.Max(s * (small ? 0.075 : 0.055) * k, 1.4);
        double hubR = s * 0.12 * k;
        double satR = Math.Max(s * (tile ? 0.068 : 0.078) * k, 1.6);

        // 内側の細い軌道（大きいサイズのアプリアイコンのみ。2重リングを表す）
        if (tile && s >= 48)
        {
            var inner = new Pen(new SolidColorBrush(Color.FromArgb(0x60, Accent.R, Accent.G, Accent.B)), Math.Max(1, s * 0.012));
            dc.DrawEllipse(null, inner, new Point(c, c), s * 0.20, s * 0.20);
        }

        // 外側の軌道（衛星の周りだけ切れ目を入れる）
        double gap = Math.Asin(Math.Min(0.95, (satR + stroke * 1.1) / ringR)) * 180 / Math.PI;
        var ringPen = new Pen(new SolidColorBrush(Accent), stroke)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };
        dc.DrawGeometry(null, ringPen, Arc(c, ringR, SatelliteAngle + gap, SatelliteAngle - gap + 360));

        // 中心のハブ
        var hubBrush = new RadialGradientBrush(AccentLight, Accent)
        {
            GradientOrigin = new Point(0.35, 0.3),
            Center = new Point(0.4, 0.35),
            RadiusX = 0.75,
            RadiusY = 0.75,
        };
        dc.DrawEllipse(hubBrush, null, new Point(c, c), hubR, hubR);

        // 衛星（第1リングのカテゴリを表す）
        var sat = Polar(c, ringR, SatelliteAngle);
        // 通知領域用は明るい/暗いどちらのタスクバーでも見えるよう、軌道と同じ青にする
        Brush satBrush = tile ? Brushes.White : new SolidColorBrush(Accent);
        dc.DrawEllipse(satBrush, null, sat, satR, satR);
    }

    private static Point Polar(double c, double r, double deg)
    {
        double rad = deg * Math.PI / 180;
        return new Point(c + r * Math.Sin(rad), c - r * Math.Cos(rad));
    }

    /// <summary>時計回りの円弧（角度は 0°=12時）。</summary>
    private static Geometry Arc(double c, double r, double fromDeg, double toDeg)
    {
        var start = Polar(c, r, fromDeg);
        var end = Polar(c, r, toDeg);
        var fig = new PathFigure { StartPoint = start, IsClosed = false };
        fig.Segments.Add(new ArcSegment(end, new Size(r, r), 0, toDeg - fromDeg > 180, SweepDirection.Clockwise, true));
        var g = new PathGeometry();
        g.Figures.Add(fig);
        return g;
    }

    /// <summary>確認用: アプリアイコン（大）と、暗い/明るいタスクバー上の通知領域アイコン。</summary>
    private static BitmapSource RenderPreview()
    {
        const int w = 640, h = 300;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x30, 0x30, 0x30)), null, new Rect(0, 0, w, h));
            dc.DrawImage(Render(256, true), new Rect(20, 22, 256, 256));

            double x = 300;
            foreach (var s in new[] { 64, 48, 32 })
            {
                dc.DrawImage(Render(s, true), new Rect(x, 30, s, s));
                x += s + 14;
            }

            // 暗い/明るいタスクバーを模した帯
            double[] trayYs = { 150, 220 };
            Color[] bars = { Color.FromRgb(0x1C, 0x1C, 0x1C), Color.FromRgb(0xEE, 0xEE, 0xEE) };
            for (int i = 0; i < 2; i++)
            {
                dc.DrawRectangle(new SolidColorBrush(bars[i]), null, new Rect(300, trayYs[i], 320, 56));
                double tx = 316;
                foreach (var s in new[] { 16, 20, 24, 32 })
                {
                    dc.DrawImage(Render(s, true), new Rect(tx, trayYs[i] + (56 - s) / 2.0, s, s));
                    tx += s + 22;
                }
                // 16px を拡大表示（ドットの見え方の確認）
                dc.DrawImage(Render(16, true), new Rect(tx + 10, trayYs[i] + 4, 48, 48));
            }
        }
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.NearestNeighbor);
        bmp.Render(visual);
        return bmp;
    }

    // =====================================================================
    // 出力
    // =====================================================================

    private static void SavePng(BitmapSource bmp, string path)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    private static byte[] PngBytes(BitmapSource bmp)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    /// <summary>
    /// ICO を書き出す。256px は PNG、それ未満は 32bit DIB（System.Drawing.Icon や古いAPIでも確実に読めるように）。
    /// </summary>
    private static void WriteIco(string path, int[] sizes, Func<int, BitmapSource> render)
    {
        var images = new List<(int Size, byte[] Data)>();
        foreach (var size in sizes)
        {
            var bmp = render(size);
            images.Add((size, size >= 256 ? PngBytes(bmp) : DibBytes(bmp, size)));
        }

        using var fs = File.Create(path);
        using var w = new BinaryWriter(fs);
        w.Write((ushort)0);            // reserved
        w.Write((ushort)1);            // type: icon
        w.Write((ushort)images.Count);

        int offset = 6 + 16 * images.Count;
        foreach (var (size, data) in images)
        {
            w.Write((byte)(size >= 256 ? 0 : size));
            w.Write((byte)(size >= 256 ? 0 : size));
            w.Write((byte)0);          // color count
            w.Write((byte)0);          // reserved
            w.Write((ushort)1);        // planes
            w.Write((ushort)32);       // bit count
            w.Write(data.Length);
            w.Write(offset);
            offset += data.Length;
        }
        foreach (var (_, data) in images) w.Write(data);
    }

    private static byte[] DibBytes(BitmapSource source, int size)
    {
        // 乗算済みアルファ → 通常のアルファ
        var bgra = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        int stride = size * 4;
        var pixels = new byte[stride * size];
        bgra.CopyPixels(pixels, stride, 0);

        int maskStride = ((size + 31) / 32) * 4;
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);

        // BITMAPINFOHEADER（高さは XOR + AND マスクで2倍）
        w.Write(40);
        w.Write(size);
        w.Write(size * 2);
        w.Write((ushort)1);
        w.Write((ushort)32);
        w.Write(0);
        w.Write(stride * size + maskStride * size);
        w.Write(0);
        w.Write(0);
        w.Write(0);
        w.Write(0);

        // XOR（色）: 下の行から
        for (int y = size - 1; y >= 0; y--)
            w.Write(pixels, y * stride, stride);

        // AND マスク: 完全透明の画素を 1
        for (int y = size - 1; y >= 0; y--)
        {
            var row = new byte[maskStride];
            for (int x = 0; x < size; x++)
                if (pixels[y * stride + x * 4 + 3] == 0) row[x / 8] |= (byte)(0x80 >> (x % 8));
            w.Write(row);
        }
        return ms.ToArray();
    }
}
