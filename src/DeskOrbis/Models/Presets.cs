using System;
using System.Collections.Generic;
using System.IO;
using DeskOrbis.Localization;

namespace DeskOrbis.Models;

public sealed record GlyphPreset(string Glyph, string Name);

/// <summary>カテゴリ用アイコン（Segoe Fluent Icons）の候補。</summary>
public static class GlyphPresets
{
    public const string Default = "";

    public static readonly IReadOnlyList<GlyphPreset> All = new GlyphPreset[]
    {
        new("", "Web"),
        new("", L.T("アプリ")),
        new("", L.T("ツール")),
        new("", L.T("ファイル")),
        new("", L.T("フォルダ")),
        new("", L.T("お気に入り")),
        new("", L.T("ホーム")),
        new("", L.T("仕事")),
        new("", L.T("開発")),
        new("", L.T("コマンド")),
        new("", L.T("メール")),
        new("", L.T("カレンダー")),
        new("", L.T("チャット")),
        new("", L.T("人")),
        new("", L.T("音楽")),
        new("", L.T("動画")),
        new("", L.T("写真")),
        new("", L.T("ゲーム")),
        new("", L.T("ショップ")),
        new("", L.T("クラウド")),
        new("", L.T("編集")),
        new("", L.T("印刷")),
        new("", L.T("電卓")),
        new("", L.T("ライブラリ")),
        new("", L.T("アイデア")),
        new("", L.T("ハート")),
        new("", L.T("設定")),
        new("", L.T("検索")),
        new("", L.T("履歴")),
    };
}

/// <summary>円（背景）の色の見本と、色文字列の扱い。</summary>
public static class AppearancePresets
{
    public const string DefaultDiscColor = "#171A20";

    public static readonly IReadOnlyList<(string Name, string Color)> DiscColors = new[]
    {
        (L.T("宇宙（既定）"), DefaultDiscColor),
        (L.T("ミッドナイト"), "#0D1B2A"),
        (L.T("ディープブルー"), "#0B2545"),
        (L.T("星雲パープル"), "#22163A"),
        (L.T("オーロラグリーン"), "#0E2420"),
        (L.T("ブラック"), "#08080A"),
        (L.T("スレート"), "#2B2F36"),
        (L.T("ワインレッド"), "#2A1218"),
    };

    public const string DefaultLightDiscColor = "#EEF2F8";

    /// <summary>ライト配色の円の色（明るい空・月の光のような淡い色）。</summary>
    public static readonly IReadOnlyList<(string Name, string Color)> LightDiscColors = new[]
    {
        (L.T("パール（既定）"), DefaultLightDiscColor),
        (L.T("ホワイト"), "#FAFBFC"),
        (L.T("ミスト"), "#E3E9F0"),
        (L.T("昼の空"), "#E2EEFB"),
        (L.T("ラベンダー"), "#EDE8F8"),
        (L.T("ミント"), "#E5F3EE"),
        (L.T("朝焼け"), "#FAEDE6"),
        (L.T("さくら"), "#F9E8EE"),
    };

    /// <summary>"#RRGGBB" または "RRGGBB" を読み取る。</summary>
    public static bool TryParseRgb(string? text, out byte r, out byte g, out byte b)
    {
        r = g = b = 0;
        var t = (text ?? "").Trim().TrimStart('#');
        if (t.Length != 6 || !int.TryParse(t, System.Globalization.NumberStyles.HexNumber, null, out int v)) return false;
        r = (byte)(v >> 16);
        g = (byte)(v >> 8);
        b = (byte)v;
        return true;
    }

    /// <summary>"#RRGGBB"（大文字）にそろえる。読めなければ null。</summary>
    public static string? Normalize(string? text) =>
        TryParseRgb(text, out var r, out var g, out var b) ? $"#{r:X2}{g:X2}{b:X2}" : null;
}

public static class ItemTypeText
{
    public static string Of(ItemType type) => type switch
    {
        ItemType.App => L.T("アプリ"),
        ItemType.File => L.T("ファイル"),
        ItemType.Folder => L.T("フォルダ"),
        ItemType.Url => "URL",
        ItemType.Group => L.T("グループ"),
        ItemType.Link => L.T("リンク"),
        ItemType.Text => L.T("定型文"),
        ItemType.Command => L.T("コマンド"),
        _ => type.ToString(),
    };
}

/// <summary>ドロップや参照で選んだパスから登録項目を作る。</summary>
public static class ItemFactory
{
    private static readonly HashSet<string> AppExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".lnk", ".bat", ".cmd", ".msc", ".appref-ms",
    };

    public static ItemType GuessType(string path)
    {
        if (Directory.Exists(path)) return ItemType.Folder;
        return AppExtensions.Contains(Path.GetExtension(path)) ? ItemType.App : ItemType.File;
    }

    public static string GuessName(string path)
    {
        if (Directory.Exists(path))
        {
            var name = Path.GetFileName(path.TrimEnd('\\', '/'));
            return string.IsNullOrEmpty(name) ? path : name;
        }
        return Path.GetFileNameWithoutExtension(path);
    }

    public static LaunchItem FromPath(string path, string categoryId) => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        CategoryId = categoryId,
        Name = GuessName(path),
        Type = GuessType(path),
        Target = path,
    };
}
