using System.Windows;
using System.Windows.Media;
using DeskOrbis.Models;
using Microsoft.Win32;

namespace DeskOrbis.Views;

/// <summary>
/// 配色（ダーク／ライト）。メニュー・検索・右クリックメニュー・ダイアログが使う色をここにまとめる。
/// ブラシは共有の1つずつを使い回し、配色を切り替えるときは色だけを書き換える（使っている画面がそのまま塗り替わる）。
/// そのため UI スレッドだけで使う（Freeze しない）。
/// </summary>
public static class Palette
{
    /// <summary>今ライト配色か。</summary>
    public static bool IsLight { get; private set; }

    // ---- メニュー（リング） ----
    public static readonly SolidColorBrush DiscStroke = new();
    public static readonly SolidColorBrush OrbitLine = new();
    public static readonly SolidColorBrush NodeFill = new();
    public static readonly SolidColorBrush NodeStroke = new();
    public static readonly SolidColorBrush HoverFill = new();
    public static readonly SolidColorBrush HoverStroke = new();
    public static readonly SolidColorBrush Accent = new();
    /// <summary>展開中だがフォーカスは外周。</summary>
    public static readonly SolidColorBrush SelectedFill = new();
    /// <summary>キーボード／操作の対象。</summary>
    public static readonly SolidColorBrush FocusFill = new();
    public static readonly SolidColorBrush FocusStroke = new();
    public static readonly SolidColorBrush FocusRingStroke = new();
    public static readonly SolidColorBrush TextMain = new();
    public static readonly SolidColorBrush TextDim = new();
    /// <summary>検索欄の「入力してください」など、さらに薄い文字。</summary>
    public static readonly SolidColorBrush TextFaint = new();
    public static readonly SolidColorBrush TextOnFocus = new();
    public static readonly SolidColorBrush ErrorFill = new();
    public static readonly SolidColorBrush ErrorText = new();
    public static readonly SolidColorBrush InfoFill = new();
    public static readonly SolidColorBrush GroupStroke = new();
    /// <summary>中心と選択中の項目を結ぶ線の下地。</summary>
    public static readonly SolidColorBrush SpokeStroke = new();
    /// <summary>線の上を流れる光の粒。</summary>
    public static readonly SolidColorBrush SpokeFlowStroke = new();
    public static readonly SolidColorBrush TrailFill = new();
    public static readonly SolidColorBrush RunningDot = new();
    /// <summary>ドラッグ中の「ここに入る」線。</summary>
    public static readonly SolidColorBrush DropLine = new();

    // ---- 星（円を宇宙に見立てた演出） ----
    public static readonly SolidColorBrush[] StarTints = { new(), new(), new() };
    public static readonly SolidColorBrush Glint = new();

    // ---- 右クリックメニュー ----
    public static readonly SolidColorBrush MenuFill = new();
    public static readonly SolidColorBrush MenuBorder = new();
    public static readonly SolidColorBrush MenuSeparator = new();

    // ---- ダイアログ（設定画面など） ----
    public static readonly SolidColorBrush DialogBackground = new();
    /// <summary>ダイアログの入力エラーの文字。</summary>
    public static readonly SolidColorBrush DialogError = new();
    /// <summary>色見本の枠など。</summary>
    public static readonly SolidColorBrush DialogOutline = new();

    static Palette() => Apply(false);

    /// <summary>設定の配色が、今ライトになるか（「Windows に合わせる」は Windows のアプリの配色を見る）。</summary>
    public static bool ResolveLight(ColorTheme theme) => theme switch
    {
        ColorTheme.Light => true,
        ColorTheme.System => WindowsAppsUseLightTheme(),
        _ => false,
    };

    /// <summary>設定に合わせて配色を切り替える（変わらなければ何もしない）。</summary>
    public static void Apply(AppSettings settings) => Apply(ResolveLight(settings.Theme));

    public static void Apply(bool light)
    {
        bool changed = IsLight != light;
        IsLight = light;
        if (changed) RefreshDialogs();
        if (light)
        {
            Set(DiscStroke, "#26000000");
            Set(OrbitLine, "#1C000000");
            Set(NodeFill, "#FFFFFFFF");
            Set(NodeStroke, "#2E000000");
            Set(HoverFill, "#FFE4EDF9");
            Set(HoverStroke, "#992F6FDB");
            Set(Accent, "#FF1D63C9");
            Set(SelectedFill, "#FFD5E5FA");
            Set(FocusFill, "#FF2F6FDB");
            Set(FocusStroke, "#FF1A4FA3");
            Set(FocusRingStroke, "#992F6FDB");
            Set(TextMain, "#FF1C2027");
            Set(TextDim, "#FF5A6372");
            Set(TextFaint, "#FF8A93A1");
            Set(TextOnFocus, "#FFFFFFFF");
            Set(ErrorFill, "#F5FDE8E6");
            Set(ErrorText, "#FFB3261E");
            Set(InfoFill, "#F5F3F6FB");
            Set(GroupStroke, "#B32F6FDB");
            Set(SpokeStroke, "#402F6FDB");
            Set(SpokeFlowStroke, "#D02F6FDB");
            Set(TrailFill, "#F5F6F8FC");
            Set(RunningDot, "#FF2F6FDB");
            Set(DropLine, "#FF2F6FDB");
            // 明るい空では、星は淡い青・灰・金で控えめに
            Set(StarTints[0], "#FF6F8FC4");
            Set(StarTints[1], "#FF9AA8C2");
            Set(StarTints[2], "#FFC49A5A");
            Set(Glint, "#FF5B86CC");
            Set(MenuFill, "#FAFFFFFF");
            Set(MenuBorder, "#26000000");
            Set(MenuSeparator, "#1F000000");
            Set(DialogBackground, "#FFF3F4F6");
            Set(DialogError, "#FFC42B1C");
            Set(DialogOutline, "#40000000");
        }
        else
        {
            Set(DiscStroke, "#30FFFFFF");
            Set(OrbitLine, "#22FFFFFF");
            Set(NodeFill, "#FF252931");
            Set(NodeStroke, "#38FFFFFF");
            Set(HoverFill, "#FF363D4C");
            Set(HoverStroke, "#80FFFFFF");
            Set(Accent, "#FF5AB0FF");
            Set(SelectedFill, "#FF1D3350");
            Set(FocusFill, "#FF2F6FDB");
            Set(FocusStroke, "#FFB8DCFF");
            Set(FocusRingStroke, "#B35AB0FF");
            Set(TextMain, "#FFE6EAF0");
            Set(TextDim, "#FF8C95A3");
            Set(TextFaint, "#FF6B7380");
            Set(TextOnFocus, "#FFFFFFFF");
            Set(ErrorFill, "#F03A1F22");
            Set(ErrorText, "#FFFFB4AB");
            Set(InfoFill, "#F0222A36");
            Set(GroupStroke, "#995AB0FF");
            Set(SpokeStroke, "#405AB0FF");
            Set(SpokeFlowStroke, "#D08CCBFF");
            Set(TrailFill, "#F0222731");
            Set(RunningDot, "#FF8CCBFF");
            Set(DropLine, "#FFB8DCFF");
            Set(StarTints[0], "#FFFFFFFF");
            Set(StarTints[1], "#FFCFE3FF");
            Set(StarTints[2], "#FFFFF1D6");
            Set(Glint, "#FFE8F2FF");
            Set(MenuFill, "#F7222731");
            Set(MenuBorder, "#40FFFFFF");
            Set(MenuSeparator, "#26FFFFFF");
            Set(DialogBackground, "#FF1E2126");
            Set(DialogError, "#FFFF8A80");
            Set(DialogOutline, "#40FFFFFF");
        }
    }

    /// <summary>
    /// ダイアログ（設定画面など）に今の配色を当てる。Fluent テーマの明暗と背景色。
    /// コンストラクターの InitializeComponent の後に呼ぶ。
    /// </summary>
    public static void ApplyTo(Window window)
    {
        window.ThemeMode = IsLight ? ThemeMode.Light : ThemeMode.Dark;
        if (!Dialogs.Contains(window))
        {
            Dialogs.Add(window);
            window.Closed += (_, _) => Dialogs.Remove(window);
        }
    }

    /// <summary>開いているダイアログ（配色を切り替えたら明暗を合わせ直す）。</summary>
    private static readonly System.Collections.Generic.List<Window> Dialogs = new();

    private static void RefreshDialogs()
    {
        foreach (var w in Dialogs.ToArray())
            w.ThemeMode = IsLight ? ThemeMode.Light : ThemeMode.Dark;
    }

    /// <summary>Windows の「アプリ モードを選ぶ」がライトか（読めなければダーク扱い）。</summary>
    public static bool WindowsAppsUseLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v != 0;
        }
        catch (System.Exception ex) when (ex is System.Security.SecurityException or System.UnauthorizedAccessException or System.IO.IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// 色を書き換える。共有のブラシは画面の型（Style・ControlTemplate）に直接書くと WPF が凍結して書き換えられなくなるため、
    /// XAML では {Binding Source={x:Static v:Palette.○○}} の形で使う。万一凍結されていても、落ちずにその色のままにする。
    /// </summary>
    private static void Set(SolidColorBrush brush, string hex)
    {
        if (brush.IsFrozen) return;
        brush.Color = (Color)ColorConverter.ConvertFromString(hex);
    }
}
