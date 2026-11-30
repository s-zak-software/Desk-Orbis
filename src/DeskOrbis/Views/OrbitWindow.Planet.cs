using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace DeskOrbis.Views;

/// <summary>
/// 惑星の演出（PlanetView）。
/// - ホーム（どの項目も選んでいないとき）: 中央を、環のある惑星にする（中央が操作の起点であることを目立たせ、
///   色を付けた外周の項目にフォーカスがあると誤解しにくくする）。カテゴリを選ぶと消える。
/// - フォーカス中の項目・カテゴリ: その丸を、指定の色（無ければ既定のフォーカスの青）の小さな惑星にする（環なし）。
/// どれも、表示しているときだけ動かし、メニューを閉じたら止める。アニメーションをオフにしていれば止まった姿。
/// </summary>
public partial class OrbitWindow
{
    private PlanetView _planet = null!;          // 中央（ホーム）
    private PlanetView _itemPlanet = null!;      // フォーカス中の外周の項目
    private PlanetView _categoryPlanet = null!;  // フォーカス中のカテゴリ（階層表示では内側で選んでいる項目）
    private bool _planetShown;
    private bool? _planetLight;

    /// <summary>惑星を作る（BuildChrome の中で、中央の円を置く直前に呼ぶ）。</summary>
    private void BuildPlanet()
    {
        _planet = new PlanetView(HubRadius, 14, ring: true, rotateSeconds: 36);
        Place(_planet, Center - _planet.Width / 2, Center - _planet.Height / 2);
        Root.Children.Add(_planet);
        _planet.Opacity = 0;
        _planet.Visibility = Visibility.Collapsed;

        // フォーカスの惑星は、丸（アイコン）の下に置く。フォーカス中の丸は背景を透明にして惑星を見せる
        _itemPlanet = new PlanetView(ItemRadius * FocusScale, 7, ring: false, rotateSeconds: 22) { Visibility = Visibility.Collapsed };
        _outerLayer.Children.Insert(_outerLayer.Children.IndexOf(_outerItems), _itemPlanet);
        _categoryPlanet = new PlanetView(CategoryRadius * FocusScale, 9, ring: false, rotateSeconds: 26) { Visibility = Visibility.Collapsed };
        Root.Children.Insert(Root.Children.IndexOf(_innerLayer), _categoryPlanet);
    }

    /// <summary>配色（ダーク・ライト）に合わせて中央の惑星の色を作る。</summary>
    private void ApplyPlanetColors()
    {
        bool light = Palette.IsLight;
        if (_planetLight == light) return;
        _planetLight = light;
        // ダーク: 夜空に浮かぶ青紫の惑星。ライト: 淡い水色〜ラベンダーの惑星（文字は濃い色のまま読める明るさ）
        _planet.SetColors(light
            ? new PlanetColors(Color.FromRgb(0xE6, 0xF0, 0xFF), Color.FromRgb(0xB9, 0xC8, 0xF4), Color.FromRgb(0x95, 0xA6, 0xE6),
                Color.FromArgb(0x80, 0x9C, 0xB4, 0xFF), Colors.White, Color.FromRgb(0x7D, 0x8F, 0xD9), Color.FromRgb(0x6F, 0x86, 0xE8), 0x30)
            : new PlanetColors(Color.FromRgb(0x7F, 0xB8, 0xFF), Color.FromRgb(0x3A, 0x4A, 0xA8), Color.FromRgb(0x1A, 0x1C, 0x4A),
                Color.FromArgb(0x90, 0x6E, 0x8C, 0xFF), Color.FromRgb(0xB8, 0xA6, 0xFF), Color.FromRgb(0xA8, 0xC4, 0xFF), Colors.White, 0x70));
    }

    private static readonly DropShadowEffect PlanetTextShadow = CreatePlanetTextShadow();

    private static DropShadowEffect CreatePlanetTextShadow()
    {
        var e = new DropShadowEffect { Color = Color.FromRgb(0x05, 0x06, 0x20), BlurRadius = 6, ShadowDepth = 0, Opacity = 0.85 };
        e.Freeze();
        return e;
    }

    /// <summary>
    /// 惑星の上の中央の文字を読みやすくする（ダークでは案内の文字を明るくして薄い影を付ける。ライトは明るい惑星なので濃い文字のまま）。
    /// </summary>
    private void SetHubTextOnPlanet(bool onPlanet)
    {
        bool dark = onPlanet && !Palette.IsLight;
        _hubSub.Foreground = dark ? TextMain : TextDim;
        _hubSub.Opacity = dark ? 0.88 : 1;
        if (_hub.Child is UIElement content) content.Effect = dark ? PlanetTextShadow : null;
    }

    /// <summary>ホームなら中央の惑星を出し、それ以外では消す（UpdateHub から）。</summary>
    private void UpdatePlanet(bool home)
    {
        ApplyPlanetColors();
        if (home != _planetShown)
        {
            _planetShown = home;
            if (home) _planet.Visibility = Visibility.Visible;
            var fade = new DoubleAnimation(home ? 1 : 0, new Duration(TimeSpan.FromMilliseconds(AnimationEnabled ? 220 : 0)));
            if (!home) fade.Completed += (_, _) => { if (!_planetShown) _planet.Visibility = Visibility.Collapsed; };
            _planet.BeginAnimation(OpacityProperty, fade);
        }
        _planet.SetActive(home && IsOpen, AnimationEnabled);
    }

    /// <summary>
    /// フォーカスの惑星を、フォーカスの輪と同じ条件で出し入れし、色をそろえる（RefreshFocus から）。
    /// 位置は配置のたびに（LayoutOuter・LayoutInner・LayoutInnerItems）フォーカスの輪と一緒に動かす。
    /// </summary>
    private void UpdateFocusPlanets()
    {
        bool light = Palette.IsLight;
        bool itemOn = _itemFocusRing.Visibility == Visibility.Visible;
        if (itemOn && FocusedNode is { } item)
            _itemPlanet.SetColors(PlanetColors.FromBase(item.Tint ?? FocusFill.Color, light));
        _itemPlanet.Visibility = itemOn ? Visibility.Visible : Visibility.Collapsed;

        // カテゴリ（階層表示中は内側で選んでいる項目）がフォーカスのとき
        bool categoryOn = _categoryFocusRing.Visibility == Visibility.Visible && _level == Level.Category;
        Color? categoryTint = InGroupMode ? InnerSelectedNode?.Tint : _categories.Find(c => c == _selected)?.Tint;
        if (categoryOn) _categoryPlanet.SetColors(PlanetColors.FromBase(categoryTint ?? FocusFill.Color, light));
        _categoryPlanet.Visibility = categoryOn ? Visibility.Visible : Visibility.Collapsed;

        _itemPlanet.SetActive(itemOn && IsOpen, AnimationEnabled);
        _categoryPlanet.SetActive(categoryOn && IsOpen, AnimationEnabled);
    }

    /// <summary>惑星の動きをすべて止める（メニューを閉じたとき）。次に開いて表示したときに、また動かす。</summary>
    private void StopPlanetAnimation()
    {
        _planet.SetActive(false, false);
        _itemPlanet.SetActive(false, false);
        _categoryPlanet.SetActive(false, false);
    }

    /// <summary>表示した直後に、出している惑星を動かす（閉じている間は止めているため）。</summary>
    private void EnsurePlanetAnimation()
    {
        _planet.SetActive(_planetShown && IsOpen, AnimationEnabled);
        UpdateFocusPlanets();
    }
}
