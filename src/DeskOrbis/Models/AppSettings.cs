using System.Collections.Generic;

namespace DeskOrbis.Models;

/// <summary>settings.json のルート。</summary>
public sealed class AppSettings
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>例: "Alt+Space", "Alt+Q", "Pause"</summary>
    public string Hotkey { get; set; } = "Alt+Space";

    /// <summary>展開アニメーションの有無。</summary>
    public bool Animation { get; set; } = true;

    /// <summary>第1リングのカテゴリ。Slot 0〜7（0=12時、時計回りに45°ずつ）。</summary>
    public List<Category> Categories { get; set; } = new();

    public List<LaunchItem> Items { get; set; } = new();
}

public sealed class Category
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>Segoe Fluent Icons のグリフ文字。</summary>
    public string Glyph { get; set; } = "";

    /// <summary>0〜7。0=12時、1=1時半 … 7=10時半。</summary>
    public int Slot { get; set; }
}

public enum ItemType
{
    App,
    File,
    Folder,
    Url,
}

public sealed class LaunchItem
{
    public string Id { get; set; } = "";
    public string CategoryId { get; set; } = "";
    public string Name { get; set; } = "";
    public ItemType Type { get; set; }

    /// <summary>パスまたはURL。環境変数（%USERPROFILE% など）を展開する。</summary>
    public string Target { get; set; } = "";

    public string? Arguments { get; set; }
    public string? WorkingDirectory { get; set; }
    public string? Icon { get; set; }

    /// <summary>"#RRGGBB" 形式。指定時は枠線色に使う。</summary>
    public string? Color { get; set; }

    public int Order { get; set; }
    public bool Enabled { get; set; } = true;
}
