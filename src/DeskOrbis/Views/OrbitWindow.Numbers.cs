using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using DeskOrbis.Localization;

namespace DeskOrbis.Views;

/// <summary>
/// Ctrl+数字で、今見えているリングの8つの位置の項目を選ぶ。数字の並びはテンキーと同じ
/// （8 上・9 右上・6 右・3 右下・2 下・1 左下・4 左・7 左上、5 は中央）。上の段の数字キーでも同じ。
/// 対象は外側のリング（中身があるとき）。外側が空なら内側のリング、ホームではカテゴリ。
/// 番号は位置に付く（外側のリングを回すと、同じ番号でも別の項目になる）。
/// Ctrl を押している間だけ、8つの位置に番号を表示する。
/// </summary>
public partial class OrbitWindow
{
    /// <summary>テンキーの数字 → リングの向き（0°=上、時計回り）。5 は中央なので含めない。</summary>
    private static readonly Dictionary<int, double> NumberAngles = new()
    {
        [8] = 0, [9] = 45, [6] = 90, [3] = 135, [2] = 180, [1] = 225, [4] = 270, [7] = 315,
    };

    private readonly Canvas _badgeLayer = new() { IsHitTestVisible = false, Visibility = Visibility.Collapsed };

    private void InitNumbers() => Root.Children.Add(_badgeLayer);

    /// <summary>押したキーが数字なら、その数字（上の段の数字キーとテンキーのどちらも）。</summary>
    private static int? DigitOf(Key key) =>
        key is >= Key.D1 and <= Key.D9 ? key - Key.D0
        : key is >= Key.NumPad1 and <= Key.NumPad9 ? key - Key.NumPad0
        : null;

    /// <summary>番号の対象: その向きにある項目と、そこを押したときの動き。</summary>
    private (Point Center, double Radius, Action Act)? NumberTarget(double angle)
    {
        static bool At(double a, double b) => AngleDistance(a, b) < 1;
        if (_windowsActive) return WindowNumberTarget(angle);

        if (_selected == null)
        {
            var cat = _categories.FirstOrDefault(c => At(TargetAngle(c), angle));
            if (cat == null) return null;
            return (PolarPoint(InnerRadius, TargetAngle(cat)), CategoryRadius, () => SelectCategory(cat));
        }

        if (OuterHasContainer && _items.Count > 0)
        {
            int n = _items.Count;
            var node = _items.FirstOrDefault(x =>
                RingOpacity(RingOffset(x.Index, _outerTween.Target, n), n) > 0.5 && At(OuterNodeTargetAngle(x), angle));
            if (node == null) return null;
            return (PolarPoint(OuterRadius, OuterNodeTargetAngle(node)), ItemRadius, () =>
            {
                // その項目にフォーカスを移してから（グループ・フォルダは中へ、ほかは起動）
                _outerCenter = (int)Math.Round(_outerTween.Target) + (int)Math.Round(RingOffset(node.Index, _outerTween.Target, n));
                _outerTween.Jump(_outerCenter);
                _level = Level.Item;
                RefreshFocus();
                if (node.CanEnter && !(node.IsGroup && ShiftDown)) EnterGroup(node, keyboard: true);
                else ActivateNode(node);
            });
        }

        if (InGroupMode)
        {
            int n = _innerNodes.Count;
            var inner = _innerNodes.FirstOrDefault(x =>
                RingOpacity(RingOffset(x.Index, _innerItemsTween.Target, n), n) > 0.5 && At(InnerNodeTargetAngle(x), angle));
            if (inner == null) return null;
            return (PolarPoint(InnerRadius, InnerNodeTargetAngle(inner)), CategoryRadius, () => OnInnerNodeClick(inner));
        }

        var category = _categories.FirstOrDefault(c => At(TargetAngle(c), angle));
        if (category == null) return null;
        return (PolarPoint(InnerRadius, TargetAngle(category)), CategoryRadius, () => SelectCategory(category));
    }

    private static Point PolarPoint(double radius, double angle)
    {
        var (x, y) = Polar(radius, angle);
        return new Point(x, y);
    }

    /// <summary>Ctrl+数字。扱ったら true。</summary>
    private bool HandleNumber(int digit)
    {
        if (_categories.Count == 0) return false;
        CancelHover();
        WithMoveSound(() =>
        {
            if (digit == 5)
            {
                // 中央を押したのと同じ（ホームでは検索・最近使った項目、それ以外はホームへ。ウィンドウのリングではリングへ戻る）
                if (_windowsActive) CloseWindows();
                else if (_selected == null) OpenSearch("");
                else GoHome();
            }
            else if (NumberAngles.TryGetValue(digit, out double angle) && NumberTarget(angle) is { } target)
            {
                target.Act();
            }
        });
        if (IsOpen) UpdateNumberBadges();
        return true;
    }

    /// <summary>Ctrl を押している間、8つの位置（と中央）に番号を出す。</summary>
    private void UpdateNumberBadges()
    {
        bool show = IsOpen && !_searchActive && _drag == null && _categories.Count > 0
            && (Keyboard.IsKeyDown(Key.LeftCtrl) || Keyboard.IsKeyDown(Key.RightCtrl));
        _badgeLayer.Children.Clear();
        _badgeLayer.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) return;

        foreach (var (digit, angle) in NumberAngles)
        {
            if (NumberTarget(angle) is not { } t) continue;
            // 項目の左上（円の外寄り）に小さく
            AddBadge(digit, new Point(t.Center.X - t.Radius * 0.72, t.Center.Y - t.Radius * 0.72));
        }
        AddBadge(5, new Point(Center, Center - HubRadius + 4));
    }

    private void AddBadge(int digit, Point center)
    {
        const double size = 19;
        var badge = new Grid { Width = size, Height = size };
        badge.Children.Add(new Ellipse { Fill = Accent, Stroke = TextOnFocus, StrokeThickness = 1.2 });
        badge.Children.Add(new TextBlock
        {
            Text = digit.ToString(), FontSize = 11.5, FontWeight = FontWeights.Bold, Foreground = TextOnFocus,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 1),
        });
        Place(badge, center.X - size / 2, center.Y - size / 2);
        _badgeLayer.Children.Add(badge);
    }

    private void HideNumberBadges()
    {
        _badgeLayer.Children.Clear();
        _badgeLayer.Visibility = Visibility.Collapsed;
    }

    /// <summary>キー操作のヒントに出す行。</summary>
    private static (string, string) NumberHint() => ("Ctrl+1〜9", L.T("その位置を選ぶ"));
}
