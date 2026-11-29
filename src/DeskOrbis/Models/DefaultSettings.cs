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

        string? parent = null; // Add で入れるグループ（null ならカテゴリの直下）
        LaunchItem Add(string cat, string name, ItemType type, string target, string? icon = null)
        {
            var item = new LaunchItem
            {
                Id = Guid.NewGuid().ToString("N"),
                CategoryId = cat,
                ParentId = parent,
                Name = name,
                Type = type,
                Target = target,
                Icon = icon,
                Order = s.Items.Count,
            };
            s.Items.Add(item);
            return item;
        }

        // Google のサービスは表示の言語に合わせて Google 側が切り替える
        Add("web", "Google", ItemType.Url, "https://www.google.com/");
        Add("web", L.T("Google マップ"), ItemType.Url, "https://www.google.com/maps");
        Add("web", L.T("Google 翻訳"), ItemType.Url, "https://translate.google.com/");
        Add("web", "YouTube", ItemType.Url, "https://www.youtube.com/");

        Add("apps", L.T("メモ帳"), ItemType.App, "notepad.exe");
        Add("apps", L.T("電卓"), ItemType.App, "calc.exe");
        Add("apps", L.T("ペイント"), ItemType.App, "mspaint.exe");
        Add("apps", L.T("エクスプローラー"), ItemType.App, "explorer.exe");

        // ツール: ふだん使うものだけを直下に置き、管理者向けのものは「管理ツール」グループにまとめる
        // Windows の設定はスタートメニューのアプリとして開く（アイコンも取れる。Windows 10 / 11 で同じ ID）
        Add("tools", L.T("Windows の設定"), ItemType.App,
            Services.CatalogApp.TargetPrefix + "windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel");
        Add("tools", L.T("タスクマネージャー"), ItemType.App, "taskmgr.exe");
        Add("tools", "Snipping Tool", ItemType.App, "snippingtool.exe");
        Add("tools", L.T("コントロールパネル"), ItemType.App, "control.exe");
        parent = Add("tools", L.T("管理ツール"), ItemType.Group, "", "").Id;
        Add("tools", L.T("コマンドプロンプト"), ItemType.App, "cmd.exe");
        Add("tools", "PowerShell", ItemType.App, "powershell.exe");
        Add("tools", L.T("リソースモニター"), ItemType.App, "resmon.exe");
        Add("tools", L.T("デバイスマネージャー"), ItemType.App, "devmgmt.msc");
        Add("tools", L.T("サービス"), ItemType.App, "services.msc");
        Add("tools", L.T("システム情報"), ItemType.App, "msinfo32.exe");
        Add("tools", L.T("文字コード表"), ItemType.App, "charmap.exe");
        parent = null;

        // Desk-Orbis の説明（インストール先に同梱している README）
        Add("files", L.T("Desk-Orbis の説明"), ItemType.File, Portable(System.IO.Path.Combine(AppContext.BaseDirectory, "README.txt")));

        // フォルダは実際の場所を使う（ダウンロードなどを別のドライブへ移している PC でも開けるように）
        Add("folders", L.T("ドキュメント"), ItemType.Folder, Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        Add("folders", L.T("ダウンロード"), ItemType.Folder,
            Services.RunningApps.KnownFolder(new Guid("374DE290-123F-4565-9164-39C4925E467B")) ?? @"%USERPROFILE%\Downloads");
        Add("folders", L.T("デスクトップ"), ItemType.Folder, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        Add("folders", L.T("ピクチャ"), ItemType.Folder, Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
        Add("folders", L.T("ビデオ"), ItemType.Folder, Environment.GetFolderPath(Environment.SpecialFolder.MyVideos));
        Add("folders", L.T("ミュージック"), ItemType.Folder, Environment.GetFolderPath(Environment.SpecialFolder.MyMusic));
        Add("folders", L.T("ユーザー"), ItemType.Folder, "%USERPROFILE%");

        // 場所が取れなかったフォルダ（空のパス）は入れない。フォルダは %USERPROFILE% などからの形で保存する
        // （設定を書き出して、別の PC・別のユーザーで読み込んでも開けるように）
        s.Items.RemoveAll(i => i.Type == ItemType.Folder && string.IsNullOrEmpty(i.Target));
        foreach (var i in s.Items)
            if (i.Type == ItemType.Folder) i.Target = Portable(i.Target);
        // この PC に無いアプリ（ストアのペイント・Snipping Tool を削除した PC、企業向けの Windows など）は入れない
        s.Items.RemoveAll(i => i.Type == ItemType.App
                               && !i.Target.StartsWith(Services.CatalogApp.TargetPrefix, StringComparison.OrdinalIgnoreCase)
                               && Services.IconProvider.ResolvePath(i.Target) == null);
        return s;
    }

    /// <summary>ユーザーのフォルダの下のパスを、%LOCALAPPDATA% / %USERPROFILE% からの形にする（起動・表示のときに展開される）。</summary>
    private static string Portable(string path)
    {
        if (string.IsNullOrEmpty(path) || path.StartsWith('%')) return path;
        foreach (var (variable, folder) in new[]
                 {
                     ("%LOCALAPPDATA%", Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)),
                     ("%USERPROFILE%", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)),
                 })
        {
            if (string.IsNullOrEmpty(folder)) continue;
            var root = folder.TrimEnd('\\');
            if (path.Equals(root, StringComparison.OrdinalIgnoreCase)) return variable;
            if (path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)) return variable + path[root.Length..];
        }
        return path;
    }
}
