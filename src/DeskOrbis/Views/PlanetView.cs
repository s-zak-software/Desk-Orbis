using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace DeskOrbis.Views;

/// <summary>惑星の色（球の明るいところ・中ほど・縁、大気、雲の帯、環、きらめき、夜の側の暗さ）。</summary>
public readonly record struct PlanetColors(
    Color Highlight, Color Mid, Color Edge, Color Glow, Color Band, Color Ring, Color Sparkle, byte ShadeAlpha)
{
    /// <summary>1つの色（項目に付けた色など）から、その色の惑星の色を作る。</summary>
    public static PlanetColors FromBase(Color c, bool light) => new(
        Highlight: Mix(c, Colors.White, light ? 0.65 : 0.5),
        Mid: c,
        Edge: Mix(c, Color.FromRgb(0x08, 0x0A, 0x24), light ? 0.35 : 0.6),
        Glow: Color.FromArgb(0x90, c.R, c.G, c.B),
        Band: Mix(c, Colors.White, 0.75),
        Ring: Mix(c, Colors.White, 0.5),
        Sparkle: light ? Mix(c, Color.FromRgb(0x30, 0x40, 0x90), 0.4) : Colors.White,
        ShadeAlpha: light ? (byte)0x30 : (byte)0x60);

    public static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));
}

/// <summary>
/// ゆっくり自転する惑星（中央のハブ、フォーカス中の項目・カテゴリで使う）。
/// 左上から光が当たった球、球の形に切り抜いた雲の帯が横へ流れる（自転）、外側の大気の光、周りのきらめき、必要なら傾いた環。
/// 動かすのは表示しているときだけ（SetActive）。
/// </summary>
public sealed class PlanetView : Canvas
{
    private const double Tilt = -18;

    private readonly double _radius;
    private readonly double _glow;
    private readonly double _rotateSeconds;
    private readonly Canvas _bands = new();
    private readonly TranslateTransform _bandShift = new();
    private readonly Ellipse _atmosphere = new();
    private readonly Ellipse _body = new();
    private readonly Ellipse _shade = new();
    private readonly Ellipse? _ringBack;
    private readonly Ellipse? _ringFront;
    private readonly Canvas _sparkles = new();
    private PlanetColors? _colors;
    private bool _animating;
    private bool _still;

    private static readonly (double X, double Y, double Size, double Period, double Delay)[] SparkleSpots =
    {
        (0.18, 0.22, 0.125, 3.2, 0.0), (0.83, 0.3, 0.09, 2.6, 0.9), (0.76, 0.82, 0.11, 3.8, 1.7),
        (0.26, 0.8, 0.08, 2.9, 2.4), (0.52, 0.06, 0.09, 3.5, 1.2), (0.95, 0.56, 0.07, 2.4, 0.5),
    };

    /// <param name="radius">球の半径。</param>
    /// <param name="glow">大気の光の広がり（球の外側）。</param>
    /// <param name="ring">傾いた環を付けるか。</param>
    /// <param name="rotateSeconds">雲の帯が一周する時間。</param>
    public PlanetView(double radius, double glow, bool ring, double rotateSeconds)
    {
        _radius = radius;
        _glow = glow;
        _rotateSeconds = rotateSeconds;
        IsHitTestVisible = false;
        double size = (radius + glow) * 2;
        Width = Height = size;
        double c = size / 2;

        _atmosphere.Width = _atmosphere.Height = size;
        Children.Add(_atmosphere);

        if (ring)
        {
            _ringBack = CreateRing(c);
            Children.Add(_ringBack);
        }

        _body.Width = _body.Height = radius * 2;
        SetLeft(_body, glow);
        SetTop(_body, glow);
        Children.Add(_body);

        var bandsHost = new Canvas
        {
            Width = radius * 2, Height = radius * 2,
            Clip = new EllipseGeometry(new Point(radius, radius), radius - 0.5, radius - 0.5),
            RenderTransform = new RotateTransform(Tilt, radius, radius),
        };
        _bands.RenderTransform = _bandShift;
        bandsHost.Children.Add(_bands);
        SetLeft(bandsHost, glow);
        SetTop(bandsHost, glow);
        Children.Add(bandsHost);

        _shade.Width = _shade.Height = radius * 2;
        SetLeft(_shade, glow);
        SetTop(_shade, glow);
        Children.Add(_shade);

        if (ring)
        {
            _ringFront = CreateRing(c);
            Children.Add(_ringFront);
        }

        _sparkles.Width = _sparkles.Height = size;
        Children.Add(_sparkles);
    }

    private Ellipse CreateRing(double c)
    {
        var ring = new Ellipse { Width = _radius * 2.7, Height = _radius * 0.62, StrokeThickness = 2.2 };
        SetLeft(ring, c - ring.Width / 2);
        SetTop(ring, c - ring.Height / 2);
        ring.RenderTransformOrigin = new Point(0.5, 0.5);
        ring.RenderTransform = new RotateTransform(Tilt);
        return ring;
    }

    /// <summary>色を変える（同じ色なら何もしない）。</summary>
    public void SetColors(PlanetColors colors)
    {
        if (_colors == colors) return;
        _colors = colors;
        _body.Fill = Freeze(new RadialGradientBrush
        {
            GradientOrigin = new Point(0.32, 0.28), Center = new Point(0.42, 0.4), RadiusX = 0.68, RadiusY = 0.68,
            GradientStops = { new GradientStop(colors.Highlight, 0), new GradientStop(colors.Mid, 0.55), new GradientStop(colors.Edge, 1) },
        });
        _shade.Fill = Freeze(new RadialGradientBrush
        {
            GradientOrigin = new Point(0.3, 0.25), Center = new Point(0.35, 0.3), RadiusX = 0.85, RadiusY = 0.85,
            GradientStops =
            {
                new GradientStop(Color.FromArgb(0, 0, 0, 0), 0),
                new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.55),
                new GradientStop(Color.FromArgb(colors.ShadeAlpha, 0x05, 0x06, 0x20), 1),
            },
        });
        var g = colors.Glow;
        double inner = _radius / (_radius + _glow);
        _atmosphere.Fill = Freeze(new RadialGradientBrush
        {
            GradientStops =
            {
                new GradientStop(Color.FromArgb(0, g.R, g.G, g.B), inner * 0.92),
                new GradientStop(g, inner * 1.02),
                new GradientStop(Color.FromArgb(0, g.R, g.G, g.B), 1),
            },
        });
        if (_ringBack != null && _ringFront != null)
        {
            var r = colors.Ring;
            var ringBrush = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
            ringBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0x10, r.R, r.G, r.B), 0));
            ringBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0xC0, r.R, r.G, r.B), 0.3));
            ringBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0xC0, r.R, r.G, r.B), 0.7));
            ringBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0x10, r.R, r.G, r.B), 1));
            ringBrush.Freeze();
            _ringBack.Stroke = ringBrush;
            _ringFront.Stroke = ringBrush;
            // 奥側は球の後ろ（上半分だけ見える）、手前側は下半分だけ
            _ringBack.Clip = new RectangleGeometry(new Rect(0, 0, _ringBack.Width, _ringBack.Height / 2));
            _ringFront.Clip = new RectangleGeometry(new Rect(0, _ringFront.Height / 2, _ringFront.Width, _ringFront.Height / 2));
        }
        BuildBands(colors.Band);
        BuildSparkles(colors.Sparkle);
        // 作り直した部品は動きが外れるので、動かしていたら掛け直す
        if (_animating || _still)
        {
            bool animate = _animating;
            _animating = _still = false;
            SetActive(true, animate);
        }
    }

    /// <summary>雲の帯。同じ並びを横に2つ並べ、左へ流し続ける（1つ分ずれたら元に戻るので切れ目が見えない）。</summary>
    private void BuildBands(Color band)
    {
        _bands.Children.Clear();
        double w = _radius * 2, h = _radius * 2;
        var rows = new (double Y, double Height, byte Alpha, double Wave)[]
        {
            (0.16, 0.07, 0x26, 0.2), (0.27, 0.05, 0x1A, 0.6), (0.38, 0.09, 0x2E, 0.1),
            (0.52, 0.06, 0x22, 0.45), (0.63, 0.1, 0x30, 0.8), (0.78, 0.06, 0x1C, 0.3),
        };
        for (int copy = 0; copy < 2; copy++)
        {
            foreach (var (y, height, alpha, wave) in rows)
            {
                for (int k = 0; k < 3; k++)
                {
                    double segW = w * (0.55 + 0.25 * Math.Sin((k + wave) * 2.1));
                    var seg = new Ellipse
                    {
                        Width = segW, Height = h * height * (0.8 + 0.4 * Math.Cos((k + wave) * 1.7)),
                        Fill = Freeze(new SolidColorBrush(Color.FromArgb(alpha, band.R, band.G, band.B))),
                    };
                    SetLeft(seg, copy * w + k * w / 3 - segW * 0.2);
                    SetTop(seg, h * y - seg.Height / 2);
                    _bands.Children.Add(seg);
                }
            }
        }
    }

    /// <summary>周りのきらめき（4方向に光が伸びる小さな星）。大きさは惑星に合わせる。</summary>
    private void BuildSparkles(Color color)
    {
        _sparkles.Children.Clear();
        double size = _sparkles.Width;
        foreach (var (x, y, rel, _, _) in SparkleSpots)
        {
            double s = Math.Max(2.5, _radius * rel);
            var star = new Path
            {
                Data = Geometry.Parse(FormattableString.Invariant($"M 0,{-s} Q 0,0 {s},0 Q 0,0 0,{s} Q 0,0 {-s},0 Q 0,0 0,{-s} Z")),
                Fill = Freeze(new SolidColorBrush(color)),
                Opacity = 0,
            };
            SetLeft(star, size * x);
            SetTop(star, size * y);
            _sparkles.Children.Add(star);
        }
    }

    /// <summary>
    /// 表示しているときだけ動かす。active が false なら止める（閉じている・隠れているとき）。
    /// animate が false（設定でアニメーションをオフ）なら止まった姿にする。
    /// </summary>
    public void SetActive(bool active, bool animate)
    {
        if (!active)
        {
            if (!_animating && !_still) return;
            _bandShift.BeginAnimation(TranslateTransform.XProperty, null);
            _atmosphere.BeginAnimation(OpacityProperty, null);
            foreach (UIElement star in _sparkles.Children) star.BeginAnimation(OpacityProperty, null);
            _animating = _still = false;
            return;
        }
        if (animate ? _animating : _still) return;
        _animating = animate;
        _still = !animate;
        if (!animate)
        {
            _bandShift.BeginAnimation(TranslateTransform.XProperty, null);
            _atmosphere.BeginAnimation(OpacityProperty, null);
            foreach (UIElement star in _sparkles.Children) star.BeginAnimation(OpacityProperty, null);
            _bandShift.X = -_radius * 0.6;
            _atmosphere.Opacity = 0.9;
            for (int i = 0; i < _sparkles.Children.Count; i++) _sparkles.Children[i].Opacity = i % 2 == 0 ? 0.55 : 0;
            return;
        }
        // 自転: 雲の帯を1つ分（球の幅）左へ流して繰り返す
        _bandShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, -_radius * 2, TimeSpan.FromSeconds(_rotateSeconds))
        {
            RepeatBehavior = RepeatBehavior.Forever,
        });
        // 大気: ゆっくり明るさが変わる
        _atmosphere.BeginAnimation(OpacityProperty, new DoubleAnimation(0.55, 1, TimeSpan.FromSeconds(3.6))
        {
            AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        });
        // きらめき: それぞれ違う間隔で、ふっと光って消える
        for (int i = 0; i < _sparkles.Children.Count && i < SparkleSpots.Length; i++)
        {
            var (_, _, _, period, delay) = SparkleSpots[i];
            var twinkle = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever, BeginTime = TimeSpan.FromSeconds(delay) };
            twinkle.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            twinkle.KeyFrames.Add(new EasingDoubleKeyFrame(0.95, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(period * 0.18)), new SineEase()));
            twinkle.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(period * 0.45)), new SineEase()));
            twinkle.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(period))));
            _sparkles.Children[i].BeginAnimation(OpacityProperty, twinkle);
        }
    }

    private static T Freeze<T>(T brush) where T : Freezable
    {
        brush.Freeze();
        return brush;
    }
}
