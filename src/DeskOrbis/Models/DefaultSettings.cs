using System;
using System.Collections.Generic;

namespace DeskOrbis.Models;

/// <summary>初回起動時のサンプル設定。</summary>
public static class DefaultSettings
{
    public static AppSettings Create()
    {
        var s = new AppSettings
        {
            GuideShown = false, // 初めての起動: 案内を出す
            Categories = new List<Category>
            {
                new() { Id = "web",     Name = "Web",      Glyph = "\uE774", Slot = 0 },
                new() { Id = "apps",    Name = "アプリ",   Glyph = "\uE71D", Slot = 1 },
                new() { Id = "tools",   Name = "ツール",   Glyph = "\uE90F", Slot = 2 },
                new() { Id = "files",   Name = "ファイル", Glyph = "\uE8A5", Slot = 4 },
                new() { Id = "folders", Name = "フォルダ", Glyph = "\uE8B7", Slot = 6 },
                // Slot 3, 5, 7 は空きスロット
            },
        };

        void Add(string cat, string name, ItemType type, string target, string? args = null)
        {
            s.Items.Add(new LaunchItem
            {
                Id = Guid.NewGuid().ToString("N"),
                CategoryId = cat,
                Name = name,
                Type = type,
                Target = target,
                Arguments = args,
                Order = s.Items.Count,
            });
        }

        Add("web", "Google", ItemType.Url, "https://www.google.com/");
        Add("web", "YouTube", ItemType.Url, "https://www.youtube.com/");
        Add("web", "GitHub", ItemType.Url, "https://github.com/");
        Add("web", "Wikipedia", ItemType.Url, "https://ja.wikipedia.org/");

        Add("apps", "メモ帳", ItemType.App, "notepad.exe");
        Add("apps", "電卓", ItemType.App, "calc.exe");
        Add("apps", "ペイント", ItemType.App, "mspaint.exe");
        Add("apps", "エクスプローラー", ItemType.App, "explorer.exe");

        Add("tools", "タスクマネージャー", ItemType.App, "taskmgr.exe");
        Add("tools", "コントロールパネル", ItemType.App, "control.exe");
        Add("tools", "コマンドプロンプト", ItemType.App, "cmd.exe");
        Add("tools", "PowerShell", ItemType.App, "powershell.exe");
        Add("tools", "文字コード表", ItemType.App, "charmap.exe");
        Add("tools", "Snipping Tool", ItemType.App, "snippingtool.exe");
        Add("tools", "リソースモニター", ItemType.App, "resmon.exe");
        Add("tools", "デバイスマネージャー", ItemType.App, "devmgmt.msc");
        Add("tools", "サービス", ItemType.App, "services.msc");
        Add("tools", "システム情報", ItemType.App, "msinfo32.exe");

        // Desk-Orbis の説明（インストール先に同梱している README）
        Add("files", "Desk-Orbis の説明", ItemType.File, System.IO.Path.Combine(AppContext.BaseDirectory, "README.txt"));

        Add("folders", "ドキュメント", ItemType.Folder, Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        Add("folders", "ダウンロード", ItemType.Folder, @"%USERPROFILE%\Downloads");
        Add("folders", "デスクトップ", ItemType.Folder, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        Add("folders", "ユーザー", ItemType.Folder, "%USERPROFILE%");

        return s;
    }
}
