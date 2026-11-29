using System;
using System.Collections.Generic;
using System.IO;

namespace DeskOrbis.Models;

public sealed record GlyphPreset(string Glyph, string Name);

/// <summary>カテゴリ用アイコン（Segoe Fluent Icons）の候補。</summary>
public static class GlyphPresets
{
    public const string Default = "";

    public static readonly IReadOnlyList<GlyphPreset> All = new GlyphPreset[]
    {
        new("", "Web"),
        new("", "アプリ"),
        new("", "ツール"),
        new("", "ファイル"),
        new("", "フォルダ"),
        new("", "お気に入り"),
        new("", "ホーム"),
        new("", "仕事"),
        new("", "開発"),
        new("", "コマンド"),
        new("", "メール"),
        new("", "カレンダー"),
        new("", "チャット"),
        new("", "人"),
        new("", "音楽"),
        new("", "動画"),
        new("", "写真"),
        new("", "ゲーム"),
        new("", "ショップ"),
        new("", "クラウド"),
        new("", "編集"),
        new("", "印刷"),
        new("", "電卓"),
        new("", "ライブラリ"),
        new("", "アイデア"),
        new("", "ハート"),
        new("", "設定"),
        new("", "検索"),
        new("", "履歴"),
    };
}

/// <summary>円（背景）の色の見本と、色文字列の扱い。</summary>
public static class AppearancePresets
{
    public const string DefaultDiscColor = "#171A20";

    public static readonly IReadOnlyList<(string Name, string Color)> DiscColors = new[]
    {
        ("宇宙（既定）", DefaultDiscColor),
        ("ミッドナイト", "#0D1B2A"),
        ("ディープブルー", "#0B2545"),
        ("星雲パープル", "#22163A"),
        ("オーロラグリーン", "#0E2420"),
        ("ブラック", "#08080A"),
        ("スレート", "#2B2F36"),
        ("ワインレッド", "#2A1218"),
    };

    public const string DefaultLightDiscColor = "#EEF2F8";

    /// <summary>ライト配色の円の色（明るい空・月の光のような淡い色）。</summary>
    public static readonly IReadOnlyList<(string Name, string Color)> LightDiscColors = new[]
    {
        ("パール（既定）", DefaultLightDiscColor),
        ("ホワイト", "#FAFBFC"),
        ("ミスト", "#E3E9F0"),
        ("昼の空", "#E2EEFB"),
        ("ラベンダー", "#EDE8F8"),
        ("ミント", "#E5F3EE"),
        ("朝焼け", "#FAEDE6"),
        ("さくら", "#F9E8EE"),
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
        ItemType.App => "アプリ",
        ItemType.File => "ファイル",
        ItemType.Folder => "フォルダ",
        ItemType.Url => "URL",
        ItemType.Group => "グループ",
        ItemType.Link => "リンク",
        ItemType.Text => "定型文",
        ItemType.Command => "コマンド",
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
