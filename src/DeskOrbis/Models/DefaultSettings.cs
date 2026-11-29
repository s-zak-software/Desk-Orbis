using System;
using System.Collections.Generic;
using DeskOrbis.Localization;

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
                new() { Id = "apps",    Name = L.T("アプリ"),   Glyph = "\uE71D", Slot = 1 },
                new() { Id = "tools",   Name = L.T("ツール"),   Glyph = "\uE90F", Slot = 2 },
                new() { Id = "files",   Name = L.T("ファイル"), Glyph = "\uE8A5", Slot = 4 },
                new() { Id = "folders", Name = L.T("フォルダ"), Glyph = "\uE8B7", Slot = 6 },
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
        Add("web", "Wikipedia", ItemType.Url, WikipediaUrl(L.Current));

        Add("apps", L.T("メモ帳"), ItemType.App, "notepad.exe");
        Add("apps", L.T("電卓"), ItemType.App, "calc.exe");
        Add("apps", L.T("ペイント"), ItemType.App, "mspaint.exe");
        Add("apps", L.T("エクスプローラー"), ItemType.App, "explorer.exe");

        Add("tools", L.T("タスクマネージャー"), ItemType.App, "taskmgr.exe");
        Add("tools", L.T("コントロールパネル"), ItemType.App, "control.exe");
        Add("tools", L.T("コマンドプロンプト"), ItemType.App, "cmd.exe");
        Add("tools", "PowerShell", ItemType.App, "powershell.exe");
        Add("tools", L.T("文字コード表"), ItemType.App, "charmap.exe");
        Add("tools", "Snipping Tool", ItemType.App, "snippingtool.exe");
        Add("tools", L.T("リソースモニター"), ItemType.App, "resmon.exe");
        Add("tools", L.T("デバイスマネージャー"), ItemType.App, "devmgmt.msc");
        Add("tools", L.T("サービス"), ItemType.App, "services.msc");
        Add("tools", L.T("システム情報"), ItemType.App, "msinfo32.exe");

        // Desk-Orbis の説明（インストール先に同梱している README）
        Add("files", L.T("Desk-Orbis の説明"), ItemType.File, System.IO.Path.Combine(AppContext.BaseDirectory, "README.txt"));

        Add("folders", L.T("ドキュメント"), ItemType.Folder, Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        Add("folders", L.T("ダウンロード"), ItemType.Folder, @"%USERPROFILE%\Downloads");
        Add("folders", L.T("デスクトップ"), ItemType.Folder, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        Add("folders", L.T("ユーザー"), ItemType.Folder, "%USERPROFILE%");

        return s;
    }

    /// <summary>表示の言語に合わせた Wikipedia（中国語は簡体字・繁体字の表記を選ぶ）。</summary>
    private static string WikipediaUrl(string language) => language switch
    {
        "zh-Hans" => "https://zh.wikipedia.org/zh-cn/",
        "zh-Hant" => "https://zh.wikipedia.org/zh-tw/",
        "pt-BR" => "https://pt.wikipedia.org/",
        "ja" or "en" or "ko" or "de" or "fr" or "es" or "vi" => $"https://{language}.wikipedia.org/",
        _ => "https://en.wikipedia.org/",
    };
}
