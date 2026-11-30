using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Microsoft.Win32;

namespace DeskOrbis.Localization;

/// <summary>対応している言語（設定・インストーラーの選択肢）。</summary>
public sealed record LanguageInfo(string Code, string NativeName);

/// <summary>
/// 表示する言語。文言は日本語をそのまま鍵にして、日本語以外のときは言語ごとの訳ファイル（Languages\{code}.json）から引く。
/// 訳ファイルに無い文言は英語、英語にも無ければ日本語のまま出す。
/// 言語はアプリの起動時に決め、途中では変えない（切り替えは再起動で反映）。
/// 言語を足すときは、Languages に訳ファイルを置き、All に1行足す。
/// </summary>
public static class L
{
    public const string Auto = "auto";
    public const string Japanese = "ja";
    public const string English = "en";

    /// <summary>対応している言語（表示はその言語自身の名前）。</summary>
    public static readonly IReadOnlyList<LanguageInfo> All = new LanguageInfo[]
    {
        new("ja", "日本語"),
        new("en", "English"),
        new("zh-Hans", "简体中文"),
        new("zh-Hant", "繁體中文"),
        new("ko", "한국어"),
        new("de", "Deutsch"),
        new("fr", "Français"),
        new("es", "Español"),
        new("pt-BR", "Português (Brasil)"),
        new("vi", "Tiếng Việt"),
    };

    /// <summary>インストーラーで選んだ言語の控え（HKCU\Software\Desk-Orbis の Language）。</summary>
    private const string InstallerKey = @"Software\Desk-Orbis";

    /// <summary>今の言語のコード（ja・en など）。</summary>
    public static string Current { get; private set; } = Japanese;

    public static bool IsJapanese => Current == Japanese;

    private static Dictionary<string, string> _map = new();
    private static Dictionary<string, string> _english = new();

    /// <summary>設定の言語（auto なら、インストーラーで選んだ言語 → Windows の表示言語）から、使う言語を決めて訳を読み込む。</summary>
    public static void Init(string? setting)
    {
        Current = Resolve(setting);
        _map = Current == Japanese ? new() : Load(Current);
        _english = Current is Japanese or English ? _map : Load(English);
    }

    /// <summary>設定の値から、実際に使う言語のコードを決める。</summary>
    public static string Resolve(string? setting)
    {
        var known = Normalize(setting);
        if (known != null) return known;
        return Normalize(InstallerLanguage()) ?? FromCulture(CultureInfo.CurrentUICulture);
    }

    /// <summary>"ja"・"zh_hans"・"pt-br" など、表記の揺れを対応言語のコードにそろえる。対応外・auto なら null。</summary>
    public static string? Normalize(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var c = code.Trim().Replace('_', '-');
        return All.FirstOrDefault(l => string.Equals(l.Code, c, StringComparison.OrdinalIgnoreCase)
                                       || string.Equals(l.Code.Replace("-", ""), c.Replace("-", ""), StringComparison.OrdinalIgnoreCase))?.Code;
    }

    /// <summary>Windows の表示言語から（対応していなければ英語）。</summary>
    public static string FromCulture(CultureInfo culture)
    {
        var name = culture.Name; // 例: ja-JP, zh-CN, zh-TW, pt-BR
        switch (culture.TwoLetterISOLanguageName)
        {
            case "ja": return Japanese;
            case "zh":
                bool traditional = name.Contains("Hant", StringComparison.OrdinalIgnoreCase)
                                   || name.EndsWith("-TW", StringComparison.OrdinalIgnoreCase)
                                   || name.EndsWith("-HK", StringComparison.OrdinalIgnoreCase)
                                   || name.EndsWith("-MO", StringComparison.OrdinalIgnoreCase);
                return traditional ? "zh-Hant" : "zh-Hans";
            case "ko": return "ko";
            case "de": return "de";
            case "fr": return "fr";
            case "es": return "es";
            case "pt": return "pt-BR";
            case "vi": return "vi";
            default: return English;
        }
    }

    private static string? InstallerLanguage()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(InstallerKey);
            return key?.GetValue("Language") as string;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    private static Dictionary<string, string> Load(string code)
    {
        try
        {
            using var stream = typeof(L).Assembly.GetManifestResourceStream($"DeskOrbis.Languages.{code}.json");
            if (stream == null) return new();
            return JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? new();
        }
        catch (JsonException)
        {
            return new();
        }
    }

    /// <summary>名前を並べるときの区切り（日本語・中国語は「、」、ほかは「, 」）。</summary>
    public static string ListSeparator => Current is Japanese or "zh-Hans" or "zh-Hant" ? "、" : ", ";

    /// <summary>文言を今の言語で返す。</summary>
    public static string T(string ja)
    {
        if (IsJapanese || string.IsNullOrEmpty(ja)) return ja;
        if (_map.TryGetValue(ja, out var text) && text.Length > 0) return text;
        ReportMissing(ja);
        if (_english.TryGetValue(ja, out var en) && en.Length > 0) return en;
        return ja;
    }

    /// <summary>{0} などの差し込みがある文言（string.Format と同じ書き方）。訳が壊れていても落ちないよう、日本語で出し直す。</summary>
    public static string F(string ja, params object?[] args)
    {
        try
        {
            return string.Format(CultureInfo.CurrentCulture, T(ja), args);
        }
        catch (FormatException)
        {
            return string.Format(CultureInfo.CurrentCulture, ja, args);
        }
    }

    // =====================================================================
    // 画面（XAML）の文言の差し替え
    // =====================================================================

    /// <summary>
    /// 画面の中の文言（TextBlock の文字、ボタンなどの表示、見出し、ツールチップ、題名）を今の言語に差し替える。
    /// XAML は日本語のまま書き、InitializeComponent の後に呼ぶ。データの結び付け（Binding）で出す文字には触れない。
    /// </summary>
    public static void Apply(DependencyObject root)
    {
        if (IsJapanese) return;
        Walk(root, new HashSet<DependencyObject>());
    }

    /// <summary>
    /// 画面の字体を表示の言語に合わせる。画面は日本語の字体（Yu Gothic UI）を先に指定しているが、
    /// 日本語以外では欧文の字体を先にする（日本語の字体では「\」が「¥」に見え、中国語・韓国語は日本語の字形になるため）。
    /// </summary>
    public static System.Windows.Media.FontFamily? UiFont => Current switch
    {
        Japanese => null,
        "zh-Hans" => new System.Windows.Media.FontFamily("Segoe UI, Microsoft YaHei UI, Microsoft YaHei"),
        "zh-Hant" => new System.Windows.Media.FontFamily("Segoe UI, Microsoft JhengHei UI, Microsoft JhengHei"),
        "ko" => new System.Windows.Media.FontFamily("Segoe UI, Malgun Gothic"),
        _ => new System.Windows.Media.FontFamily("Segoe UI, Yu Gothic UI"),
    };

    /// <summary>日本語の字体を先に指定している画面・部品の字体を、表示の言語に合ったものにする。</summary>
    public static void ApplyFont(Control control)
    {
        if (UiFont is { } font && control.FontFamily?.Source.StartsWith("Yu Gothic UI", StringComparison.OrdinalIgnoreCase) == true)
            control.FontFamily = font;
    }

    private static void Walk(DependencyObject node, HashSet<DependencyObject> seen)
    {
        if (!seen.Add(node)) return;
        if (node is Control control) ApplyFont(control);
        if (node is Window w) Replace(w, Window.TitleProperty);
        if (node is TextBlock tb && tb.Inlines.Count <= 1) Replace(tb, TextBlock.TextProperty);
        if (node is ContentControl cc) Replace(cc, ContentControl.ContentProperty);
        if (node is HeaderedContentControl hc) Replace(hc, HeaderedContentControl.HeaderProperty);
        if (node is HeaderedItemsControl hi) Replace(hi, HeaderedItemsControl.HeaderProperty);
        if (node is FrameworkElement fe) Replace(fe, FrameworkElement.ToolTipProperty);
        if (node is ListView { View: GridView grid })
            foreach (var column in grid.Columns)
                if (column.Header is string header) column.Header = T(header);
        if (node is FrameworkElement { ContextMenu: { } menu }) Walk(menu, seen);

        foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>().ToList())
            Walk(child, seen);
    }

    private static void Replace(DependencyObject d, DependencyProperty property)
    {
        if (BindingOperations.IsDataBound(d, property)) return;
        if (d.ReadLocalValue(property) is string text && HasJapanese(text))
            d.SetValue(property, T(text));
    }

    internal static bool HasJapanese(string s) =>
        s.Any(c => c is >= '\u3040' and <= '\u30ff' or >= '\u4e00' and <= '\u9fff' or >= '\uff00' and <= '\uffef');

    // =====================================================================
    // 訳し漏れの記録（開発版だけ）
    // =====================================================================

    private static readonly HashSet<string> Missing = new();

    [System.Diagnostics.Conditional("DEBUG")]
    private static void ReportMissing(string ja)
    {
        if (!HasJapanese(ja)) return;
        lock (Missing)
        {
            if (!Missing.Add(ja)) return;
            try
            {
                File.AppendAllText(Path.Combine(Path.GetTempPath(), $"deskorbis_missing_{Current}.txt"),
                    ja.Replace("\r", "\\r").Replace("\n", "\\n") + Environment.NewLine);
            }
            catch (IOException)
            {
            }
        }
    }
}
