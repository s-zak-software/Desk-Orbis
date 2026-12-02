using System;
using System.IO;
using System.Linq;
using DeskOrbis.Models;
using DeskOrbis.Services;
using DeskOrbis.Localization;

namespace DeskOrbis.Views;

/// <summary>
/// 名前の変更（F2、または右クリックの「名前の変更」）。
/// ・登録した項目・グループ・カテゴリ: 名前を変える（リンクはリンク元の名前）。
///   ファイル・フォルダの項目は、実際のファイル（フォルダ）の名前も一緒に変えられる（選んだときだけ）。
/// ・フォルダの中身（実際のファイル・フォルダ）: 実際の名前を変える。
/// 変えた後も、同じ項目にフォーカスを残す。
/// </summary>
public partial class OrbitWindow
{
    /// <summary>F2: 今フォーカスしているもの（外周の項目、内側で選んでいる項目、カテゴリ）の名前を変える。</summary>
    private void RenameFocused()
    {
        if (_selected == null) return;
        if (_level == Level.Item && FocusedNode is { } node) RenameNode(node);
        else if (_level == Level.Category && InGroupMode && InnerSelectedNode is { } inner) RenameNode(inner);
        else if (_level == Level.Category && !InGroupMode) RenameCategory(_selected.Category);
    }

    /// <summary>名前を変えられる項目か（「ほか N 件…」は変えられない）。</summary>
    private static bool CanRename(LaunchItem item) => !FolderBrowser.IsMore(item);

    private void RenameNode(ItemNode node)
    {
        var item = node.Item;
        if (!CanRename(item)) return;
        if (FolderBrowser.IsVirtual(item))
        {
            RenameOnDisk(node);
            return;
        }
        if (!EnsureEditable()) return;

        // リンクはリンク元の名前を変える（どこに置いたリンクも、リンク元の名前で表示されるため）
        var target = item.Type == ItemType.Link ? ItemTree.Resolve(_getSettings(), item) : item;
        if (target == null) return;
        string? path = target.Type is ItemType.File or ItemType.Folder ? Environment.ExpandEnvironmentVariables(target.Target.Trim()) : null;
        bool onDisk = path != null && (File.Exists(path) || Directory.Exists(path));
        bool isDir = onDisk && Directory.Exists(path);

        var dlg = new RenameDialog(
            L.F("「{0}」の新しい名前を入力してください。", target.Name),
            target.Name,
            selectBaseName: false,
            !onDisk ? null
                : isDir ? L.F("実際のフォルダの名前も変更する（{0}）", Path.GetFileName(path!))
                : L.F("実際のファイルの名前も変更する（{0}）", Path.GetFileName(path!)),
            onDisk && !isDir ? L.T("拡張子（.docx など）を書かなかったときは、今の拡張子を付けます。") : null,
            (name, withFile) => withFile ? ValidateFileName(path!, DiskName(path!, name, isDir)) : null)
        { Owner = this };
        if (WithDialog(() => dlg.ShowDialog()) != true) return;

        string? newPath = null;
        if (dlg.RenameFile)
        {
            newPath = Path.Combine(Path.GetDirectoryName(path!)!, DiskName(path!, dlg.NewName, isDir));
            if (!MoveOnDisk(path!, newPath)) return;
        }

        string newName = dlg.NewName;
        ApplyEditHere(s =>
        {
            var t = s.Items.FirstOrDefault(i => i.Id == target.Id);
            if (t == null) return;
            t.Name = newName;
            if (newPath == null) return;
            // 同じファイルを指しているほかの項目も、新しい場所に合わせる
            foreach (var other in s.Items.Where(i => i.Type is ItemType.File or ItemType.Folder
                && string.Equals(Environment.ExpandEnvironmentVariables(i.Target.Trim()), path, StringComparison.OrdinalIgnoreCase)))
                other.Target = ReplaceFileName(other.Target, Path.GetFileName(newPath));
        });
        RefocusItem(id => id == item.Id);
    }

    private void RenameCategory(Category category)
    {
        if (!EnsureEditable()) return;
        var dlg = new RenameDialog(L.F("「{0}」の新しい名前を入力してください。", category.Name), category.Name, false, null, null, (_, _) => null) { Owner = this };
        if (WithDialog(() => dlg.ShowDialog()) != true) return;
        string newName = dlg.NewName;
        ApplyEdit(s =>
        {
            var c = s.Categories.FirstOrDefault(x => x.Id == category.Id);
            if (c != null) c.Name = newName;
        }, category.Id);
    }

    /// <summary>フォルダの中身（実際のファイル・フォルダ）の名前を変える。</summary>
    private void RenameOnDisk(ItemNode node)
    {
        if (_selected == null) return;
        if (!_items.Contains(node))
        {
            // 内側で選んでいるフォルダは、中を開いているので変えない
            ShowMessage(L.T("中を開いているフォルダの名前は変更できません。1つ上に戻ってから変更してください。"), isError: false);
            return;
        }
        string path = node.Item.Target;
        bool isDir = Directory.Exists(path);
        string current = Path.GetFileName(path);
        var dlg = new RenameDialog(
            L.F("「{0}」の新しい名前を入力してください。", current), current, selectBaseName: !isDir, null, null,
            (name, _) => ValidateFileName(path, name))
        { Owner = this };
        if (WithDialog(() => dlg.ShowDialog()) != true) return;

        string newPath = Path.Combine(Path.GetDirectoryName(path)!, dlg.NewName);
        if (!MoveOnDisk(path, newPath)) return;
        FolderBrowser.ClearCache();
        BuildItemNodes(_selected.Category);
        RefocusItem(id => string.Equals(id, FolderBrowser.IdPrefix + newPath, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 作り直した外周で、名前を変えた項目にフォーカスを戻す
    /// （内側で選んでいた項目も、作り直すと1つ上の階層の外周に並ぶので、そこにフォーカスする）。
    /// </summary>
    private void RefocusItem(Func<string, bool> match)
    {
        int index = _items.FindIndex(n => match(n.Item.Id));
        if (index < 0)
        {
            RefreshFocus();
            return;
        }
        _outerCenter = index;
        _outerTween.Jump(index);
        _level = Level.Item;
        RefreshFocus();
    }

    /// <summary>実際のファイル名: ファイルで拡張子を書かなかったときは、今の拡張子を付ける。</summary>
    private static string DiskName(string path, string name, bool isDir)
    {
        if (isDir) return name;
        string ext = Path.GetExtension(path);
        return ext.Length > 0 && !name.EndsWith(ext, StringComparison.OrdinalIgnoreCase) ? name + ext : name;
    }

    private static string? ValidateFileName(string oldPath, string newName)
    {
        if (newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || newName.Trim('.', ' ').Length == 0)
            return L.T("ファイル名に使えない文字が含まれています（\\ / : * ? \" < > |）。");
        string newPath = Path.Combine(Path.GetDirectoryName(oldPath)!, newName);
        bool sameFile = string.Equals(newPath, oldPath, StringComparison.OrdinalIgnoreCase);
        if (!sameFile && (File.Exists(newPath) || Directory.Exists(newPath)))
            return L.T("同じ名前のファイルかフォルダが既にあります。");
        return null;
    }

    private bool MoveOnDisk(string oldPath, string newPath)
    {
        if (string.Equals(oldPath, newPath, StringComparison.Ordinal)) return true;
        try
        {
            bool isDir = Directory.Exists(oldPath);
            if (string.Equals(oldPath, newPath, StringComparison.OrdinalIgnoreCase))
            {
                // 大文字・小文字だけの変更は、一度別の名前を経由する
                string temp = oldPath + ".rename-" + Guid.NewGuid().ToString("N")[..8];
                Move(oldPath, temp, isDir);
                Move(temp, newPath, isDir);
            }
            else
            {
                Move(oldPath, newPath, isDir);
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowMessage(L.F("名前を変更できませんでした: {0}", ex.Message));
            return false;
        }

        static void Move(string from, string to, bool dir)
        {
            if (dir) Directory.Move(from, to);
            else File.Move(from, to);
        }
    }

    /// <summary>登録した場所の書き方（%USERPROFILE% など）を保ったまま、最後のファイル名だけを差し替える。</summary>
    private static string ReplaceFileName(string target, string newFileName)
    {
        string t = target.Trim().TrimEnd('\\', '/');
        int cut = t.LastIndexOfAny(new[] { '\\', '/' });
        return cut < 0 ? newFileName : t[..(cut + 1)] + newFileName;
    }
}
