using System;
using System.IO;
using System.Linq;
using System.Windows;
using DeskOrbis.Models;
using DeskOrbis.Services;
using DeskOrbis.Localization;

namespace DeskOrbis.Views;

/// <summary>
/// エクスプローラーなどからファイル・フォルダをメニューへドロップして登録する。
/// ドラッグしたまま Alt+Space でメニューを開き、カテゴリ・グループの上、または外周のリングに落とす。
/// ドラッグ中にカテゴリの上で少し止めると、そのカテゴリが開く（中のリングへも落とせる）。
/// </summary>
public partial class OrbitWindow
{
    /// <summary>ドラッグ中にカテゴリの上で止めてから開くまでの時間。</summary>
    private const int FileDragOpenMs = 600;

    private CategoryNode? _fileDragHover;
    private DateTime _fileDragHoverSince;

    private sealed record FileDropTarget(string CategoryId, string? GroupId, string Place, Point? RingCenter, double RingRadius);

    private void InitFileDrop()
    {
        AllowDrop = true;
        DragEnter += OnFileDragOver;
        DragOver += OnFileDragOver;
        DragLeave += (_, _) => HideFileDropVisuals();
        Drop += OnFileDrop;
    }

    private void OnFileDragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        if (!e.Data.GetDataPresent(DataFormats.FileDrop) || _searchActive || _drag != null || !IsOpen) return;

        var p = e.GetPosition(Root);
        SpringOpenCategory(p);
        var target = FindFileDropTarget(p);
        ShowFileDropVisuals(target, p);
        if (target != null) e.Effects = DragDropEffects.Copy;
    }

    /// <summary>ドラッグ中にカテゴリの上で少し止めると、そのカテゴリを開く（マウスを乗せたときの展開の代わり）。</summary>
    private void SpringOpenCategory(Point p)
    {
        var node = CategoryAt(p);
        if (node == null || node == _selected)
        {
            _fileDragHover = null;
            return;
        }
        if (node != _fileDragHover)
        {
            _fileDragHover = node;
            _fileDragHoverSince = DateTime.UtcNow;
            return;
        }
        if ((DateTime.UtcNow - _fileDragHoverSince).TotalMilliseconds >= FileDragOpenMs)
        {
            _fileDragHover = null;
            SelectCategory(node);
        }
    }

    /// <summary>落とし先: カテゴリ・グループの上ならその中、外周のリングなら今開いているまとまり。</summary>
    private FileDropTarget? FindFileDropTarget(Point p)
    {
        var settings = _getSettings();
        var cat = CategoryAt(p);
        if (cat != null)
            return new FileDropTarget(cat.Category.Id, null, cat.Category.Name, ShellCenter(cat.Shell, CategoryRadius), CategoryRadius);
        if (_selected == null) return null;
        var catId = _selected.Category.Id;

        foreach (var n in _innerNodes)
            if (n.IsGroup && n.Shell.IsHitTestVisible && Hit(n.Shell, CategoryRadius, p))
                return new FileDropTarget(catId, n.Item.Id, n.DisplayName, ShellCenter(n.Shell, CategoryRadius), CategoryRadius);
        foreach (var n in _items)
            if (n.IsGroup && n.Shell.IsHitTestVisible && Hit(n.Shell, ItemRadius, p))
                return new FileDropTarget(catId, n.Item.Id, n.DisplayName, ShellCenter(n.Shell, ItemRadius), ItemRadius);

        // それ以外（外周のリングのあたり）: 今開いているまとまり。フォルダの中身を表示している場所には登録できない
        double dist = DistanceFromCenter(p);
        if (dist <= InnerRadius + CategoryRadius) return null;
        string? groupId = OuterHasContainer ? OuterContainerId : InnerContainerId;
        if (FolderBrowser.IsFolderContainer(groupId)) return null;
        var place = groupId == null ? _selected.Category.Name : settings.Items.FirstOrDefault(i => i.Id == groupId)?.Name ?? "";
        return new FileDropTarget(catId, groupId, place, null, 0);
    }

    private void ShowFileDropVisuals(FileDropTarget? target, Point p)
    {
        _dropGap.Visibility = Visibility.Collapsed;
        _dropRing.Visibility = target?.RingCenter != null ? Visibility.Visible : Visibility.Collapsed;
        if (target?.RingCenter is Point rc)
        {
            _dropRing.Width = _dropRing.Height = (target.RingRadius + 6) * 2;
            PlaceCentered(_dropRing, rc.X, rc.Y);
        }
        if (target == null)
        {
            _dropHint.Visibility = Visibility.Collapsed;
            return;
        }
        _dropHintText.Text = L.F("「{0}」に登録", target.Place);
        _dropHintText.Foreground = TextMain;
        _dropHint.Background = TrailFill;
        _dropHint.Visibility = Visibility.Visible;
        _dropHint.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Place(_dropHint, p.X - _dropHint.DesiredSize.Width / 2, p.Y + 22);
    }

    private void HideFileDropVisuals()
    {
        _fileDragHover = null;
        _dropRing.Visibility = Visibility.Collapsed;
        _dropGap.Visibility = Visibility.Collapsed;
        _dropHint.Visibility = Visibility.Collapsed;
    }

    private void OnFileDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var p = e.GetPosition(Root);
        var target = e.Data.GetDataPresent(DataFormats.FileDrop) && !_searchActive && IsOpen ? FindFileDropTarget(p) : null;
        HideFileDropVisuals();
        if (target == null || e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
        if (!EnsureEditable()) return;

        var valid = paths.Where(path => File.Exists(path) || Directory.Exists(path)).ToList();
        if (valid.Count == 0) return;
        var added = valid.Select(path => ItemFactory.FromPath(path, target.CategoryId)).ToList();
        bool saved = ApplyEdit(s =>
        {
            foreach (var item in added)
            {
                item.ParentId = target.GroupId;
                item.Order = ItemTree.NextOrder(s, item.CategoryId, item.ParentId);
                s.Items.Add(item);
            }
        }, target.CategoryId, target.GroupId);
        if (!saved) return;

        // 落とした後は、登録先を表示した状態でメニューを前面に戻す
        Activate();
        FocusForTyping();
        ShowMessage(added.Count == 1
            ? L.F("「{0}」を「{1}」に登録しました。", added[0].Name, target.Place)
            : L.F("{0} 件を「{1}」に登録しました。", added.Count, target.Place), isError: false);
    }
}
