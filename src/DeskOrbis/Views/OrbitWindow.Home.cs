using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DeskOrbis.Models;
using DeskOrbis.Services;
using DeskOrbis.Localization;

namespace DeskOrbis.Views;

/// <summary>
/// ホーム（カテゴリを選ぶ前）に、よく使う項目を外側のリングに並べる。
/// 起動の回数（古いものほど軽く数える）から上位を選び、クリックで起動する。
/// </summary>
public partial class OrbitWindow
{
    private const int HomeItemCount = 6;
    /// <summary>この日数で重みが半分になる（最近よく使うものを上に）。</summary>
    private const double FrequencyHalfLifeDays = 30;

    private readonly Canvas _homeLayer = new();
    private readonly List<(LaunchItem Item, Border Shell)> _homeNodes = new();

    /// <summary>ホームの円の大きさ（よく使う項目を出すときは外側のリングまで）。</summary>
    private double HomeDiscScale => _homeNodes.Count > 0 ? 1.0 : DiscRadiusHome / DiscRadiusFull;

    private void InitHome()
    {
        _homeLayer.Visibility = Visibility.Collapsed;
        Root.Children.Insert(Root.Children.IndexOf(_outerLayer) + 1, _homeLayer);
    }

    /// <summary>よく使う項目（上位 HomeItemCount 件）。登録項目とスタートメニューのアプリ。</summary>
    private List<LaunchItem> FrequentItems()
    {
        var settings = _getSettings();
        if (!settings.HistoryEnabled || !settings.ShowFrequentOnHome) return new List<LaunchItem>();

        var items = settings.Items.Where(i => i.Enabled && ItemTree.IsLaunchable(i)).GroupBy(i => i.Id).ToDictionary(g => g.Key, g => g.First());
        var categories = settings.Categories.Select(c => c.Id).ToHashSet();
        var apps = settings.SearchStartMenuApps
            ? _apps.Apps.GroupBy(a => a.HistoryId).ToDictionary(g => g.Key, g => g.First())
            : new Dictionary<string, CatalogApp>();
        var now = DateTime.Now;

        return _history.Entries
            .Select(e =>
            {
                LaunchItem? item = items.TryGetValue(e.ItemId, out var it) && categories.Contains(it.CategoryId) ? it
                    : apps.TryGetValue(e.ItemId, out var app) ? app.ToItem()
                    : null;
                double days = Math.Max(0, (now - e.LaunchedAt).TotalDays);
                double score = Math.Max(1, e.Count) * Math.Pow(0.5, days / FrequencyHalfLifeDays);
                return (Item: item, Score: score, e.LaunchedAt);
            })
            .Where(x => x.Item != null)
            .OrderByDescending(x => x.Score).ThenByDescending(x => x.LaunchedAt)
            .Take(HomeItemCount)
            .Select(x => x.Item!)
            .ToList();
    }

    /// <summary>ホームのよく使う項目を作り直す（メニューを開くたび）。</summary>
    private void BuildHomeNodes()
    {
        _homeLayer.Children.Clear();
        _homeNodes.Clear();
        var list = FrequentItems();
        int n = list.Count;
        for (int i = 0; i < n; i++)
        {
            var item = list[i];
            var shell = CreateShell(ItemRadius);
            ImageSource? icon = IconProvider.IsNetworkPath(item.Target)
                ? (_icons.TryGetCached(item, out var cached) ? cached : null)
                : _icons.Get(item);
            shell.Child = WithRunningDot(icon != null ? IconImage(icon) : ItemGlyph(item.Type), _running.IsRunning(item), 4);
            shell.ToolTip = L.F("{0}（よく使う項目）\n{1}", item.Name, item.Target);
            shell.MouseEnter += (_, _) => ApplyShellState(shell, NodeState.Hover, NodeStroke, NodeState.Normal);
            shell.MouseLeave += (_, _) => ApplyShellState(shell, NodeState.Normal, NodeStroke, NodeState.Hover);
            var captured = item;
            OnClick(shell, () => RunItem(captured, shell));

            var label = new TextBlock
            {
                Text = item.Name, FontSize = 11, Foreground = TextMain, MaxWidth = 104,
                TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center,
            };
            var labelHost = new Grid { Width = 120, Children = { label }, IsHitTestVisible = false };

            // 上から時計回りに等間隔
            var (x, y) = Polar(OuterRadius, i * 360.0 / n);
            Place(shell, x - ItemRadius, y - ItemRadius);
            Place(labelHost, x - 60, y + ItemRadius + 4);
            _homeLayer.Children.Add(shell);
            _homeLayer.Children.Add(labelHost);
            _homeNodes.Add((item, shell));
        }
    }

    /// <summary>ホームのときだけ表示する（カテゴリを選んだ・検索中・ドラッグ中は隠す）。</summary>
    private void UpdateHomeLayer()
    {
        bool show = _homeNodes.Count > 0 && _selected == null && !_searchActive;
        var v = show ? Visibility.Visible : Visibility.Collapsed;
        if (_homeLayer.Visibility == v) return;
        _homeLayer.Visibility = v;
        if (show && AnimationEnabled) Animate(_homeLayer, OpacityProperty, 0, 1);
        else SetNow(_homeLayer, OpacityProperty, 1);
    }
}
