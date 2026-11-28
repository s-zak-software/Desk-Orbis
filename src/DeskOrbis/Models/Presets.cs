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
