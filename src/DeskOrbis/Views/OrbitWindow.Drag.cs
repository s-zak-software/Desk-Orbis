using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using DeskOrbis.Models;
using DeskOrbis.Services;
using DeskOrbis.Localization;

namespace DeskOrbis.Views;

/// <summary>
/// マウスのドラッグで項目・カテゴリを動かす。
/// - 押したまま少し動かすとドラッグ開始（動かさずに離せば従来どおりクリック）。
/// - 同じリングの上: 指した位置（いちばん近い項目の場所）へ並べ替え。ドラッグ中はほかの項目がよけて、入る場所を見せる。
/// - 別のリング（内側⇔外周）の上: その位置（項目と項目の間）へ移動。
/// - グループの真ん中・カテゴリの上に落とす: その中へ移動（グループの縁なら、そのグループの位置への並べ替え）。
/// - カテゴリ同士: 方向（スロット）を入れ替え。空いている方向へも移せる。
/// </summary>
public partial class OrbitWindow
{
    private const double DragThreshold = 6;     // これ以上動かしたらドラッグとみなす
    private const double DragSettleMs = 220;    // 落とした後、項目が新しい位置へ動く時間

    private enum DropKind { CategorySlot, Into, Insert, Invalid }

    private sealed class DropTarget
    {
        public required DropKind Kind { get; init; }
        public required string Hint { get; init; }
        public int Slot { get; init; }
        public string CategoryId { get; init; } = "";
        public string? GroupId { get; init; }
        public string? AfterId { get; init; }
        public string? BeforeId { get; init; }
        /// <summary>落とし先の目印（輪）の中心と半径。</summary>
        public Point? RingCenter { get; init; }
        public double RingRadius { get; init; }
        /// <summary>並べ替えで入る位置の目印（リングを横切る線）の向きと半径。</summary>
        public double? GapAngle { get; init; }
        public double GapRadius { get; init; }
        public double GapLength { get; init; }
        /// <summary>移動先の表示名（完了メッセージ用）。</summary>
        public string? PlaceName { get; init; }
        /// <summary>同じリングでの並べ替え: 動かす項目の今の段数と、入る段数（見本でほかの項目をずらすため）。</summary>
        public double? FromK { get; init; }
        public double? ToK { get; init; }
        public bool InnerRing { get; init; }
    }

    private sealed class DragState
    {
        public required FrameworkElement Element { get; init; }
        public CategoryNode? Category { get; init; }
        public ItemNode? Node { get; init; }
        public bool FromInner { get; init; }
        public required Border Ghost { get; init; }
        public required double GhostRadius { get; init; }
        public DropTarget? Target { get; set; }
    }

    private readonly Canvas _dragLayer = new() { IsHitTestVisible = false };
    private readonly Ellipse _dropRing = new()
    {
        Stroke = Accent, StrokeThickness = 2.5, Visibility = Visibility.Collapsed,
        Effect = MakeGlow(),
    };
    private readonly Line _dropGap = new()
    {
        Stroke = Palette.DropLine, StrokeThickness = 3, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
        Visibility = Visibility.Collapsed, Effect = MakeGlow(),
    };
    private readonly Border _dropHint = new()
    {
        CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 2, 8, 3), Visibility = Visibility.Collapsed,
    };
    private readonly TextBlock _dropHintText = new() { FontSize = 11 };

    private (FrameworkElement Element, Point Start, object Node)? _press;
    private DragState? _drag;

    /// <summary>グループのこの割合より内側に落とすと「中へ」、外側（縁）なら並べ替え。</summary>
    private const double GroupIntoZone = 0.6;

    /// <summary>並べ替えの見本（ほかの項目がよける動き）を少しずつ進める。</summary>
    private System.Windows.Threading.DispatcherTimer? _dragShiftTimer;

    private void InitDrag()
    {
        _dropHint.Child = _dropHintText;
        _dragLayer.Children.Add(_dropRing);
        _dragLayer.Children.Add(_dropGap);
        _dragLayer.Children.Add(_dropHint);
        Root.Children.Add(_dragLayer);
    }

    /// <summary>クリック（押した要素の上で離す）に加えて、押したまま動かすとドラッグできるようにする。</summary>
    private void OnClickOrDrag(FrameworkElement element, Action action, object node)
    {
        element.MouseLeftButtonDown += (_, e) =>
        {
            element.CaptureMouse();
            _press = (element, e.GetPosition(Root), node);
            CancelHover(); // 押している間に（ホバーで）グループが開いて、つかんだ項目が消えないように
            e.Handled = true;
        };
        element.MouseLeftButtonUp += (_, e) =>
        {
            if (!element.IsMouseCaptured) return;
            e.Handled = true;
            if (_drag != null && _drag.Element == element)
            {
                var drop = e.GetPosition(Root);
                FinishDrag(drop);
                element.ReleaseMouseCapture();
                return;
            }
            _press = null;
            element.ReleaseMouseCapture();
            var p = e.GetPosition(element);
            if (p.X >= 0 && p.Y >= 0 && p.X <= element.ActualWidth && p.Y <= element.ActualHeight)
                action();
        };
        element.LostMouseCapture += (_, _) =>
        {
            if (_drag != null && _drag.Element == element) CancelDrag();
            if (_press?.Element == element) _press = null;
        };
    }

    /// <summary>マウスの移動。ドラッグ中（または始まった）なら true（ホバー展開などは行わない）。</summary>
    private bool HandleDragMove(Point p)
    {
        if (_drag != null)
        {
            UpdateDrag(p);
            return true;
        }
        if (_press is not { } press) return false;
        if (Mouse.LeftButton != MouseButtonState.Pressed)
        {
            _press = null;
            return false;
        }
        if ((p - press.Start).Length < DragThreshold) return false;
        _press = null;
        if (BeginDrag(press.Element, press.Node, p)) return true;
        // ドラッグできなかった（設定画面を開いているなど）: 離したときにクリック（起動）として扱わない
        if (press.Element.IsMouseCaptured) press.Element.ReleaseMouseCapture();
        return false;
    }

    private bool BeginDrag(FrameworkElement element, object node, Point p)
    {
        if (_searchActive || _launching || _effectPlaying || !element.IsMouseCaptured) return false;
        if (!_canEdit())
        {
            ShowMessage(L.T("設定画面を開いている間は、メニューからは並べ替えできません。"));
            return false;
        }

        CategoryNode? cat = null;
        ItemNode? item = null;
        bool fromInner = false;
        if (node is CategoryNode c && _categories.Contains(c) && !InGroupMode) cat = c;
        else if (node is ItemNode v && FolderBrowser.IsVirtual(v.Item)) return false; // フォルダの中身は登録項目ではない
        else if (node is ItemNode n && _items.Contains(n)) item = n;
        else if (node is ItemNode m && _innerNodes.Contains(m)) { item = m; fromInner = true; }
        else return false;

        CancelHover();
        EndTransition();
        HideMessage();

        double radius = cat != null ? CategoryRadius : ItemRadius;
        var ghost = CreateShell(radius);
        ghost.Child = cat != null ? CategoryGhostContent(cat) : ItemGhostContent(item!);
        ghost.Background = FocusFill;
        ghost.BorderBrush = FocusStroke;
        ghost.BorderThickness = new Thickness(1.5);
        ghost.Effect = FocusGlow;
        ghost.Opacity = 0.92;
        ghost.Cursor = null;
        ((ScaleTransform)ghost.RenderTransform).ScaleX = 1.08;
        ((ScaleTransform)ghost.RenderTransform).ScaleY = 1.08;
        _dragLayer.Children.Insert(0, ghost); // 目印はつかんだ項目より手前に出す

        _drag = new DragState
        {
            Element = element, Category = cat, Node = item, FromInner = fromInner,
            Ghost = ghost, GhostRadius = radius,
        };
        // 元の場所は薄く残す
        if (element is Border { Child: UIElement child }) child.Opacity = 0.25;
        UpdateDrag(p);
        return true;
    }

    private UIElement CategoryGhostContent(CategoryNode node) => new TextBlock
    {
        Text = node.Category.Glyph, FontFamily = IconFont, FontSize = 21, Foreground = TextOnFocus,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };

    private UIElement ItemGhostContent(ItemNode node)
    {
        if (node.IsGroup) return GroupGlyphElement(node.Item.Icon);
        var target = node.Resolved!;
        ImageSource? icon = IconProvider.IsNetworkPath(target.Target)
            ? (_icons.TryGetCached(target, out var cached) ? cached : null)
            : _icons.Get(target);
        return icon != null ? IconImage(icon) : ItemGlyph(target.Type);
    }

    private void UpdateDrag(Point p)
    {
        var d = _drag!;
        Place(d.Ghost, p.X - d.GhostRadius, p.Y - d.GhostRadius);
        d.Target = FindDropTarget(p);
        var t = d.Target;

        _dropRing.Visibility = t?.RingCenter != null ? Visibility.Visible : Visibility.Collapsed;
        if (t?.RingCenter is Point rc)
        {
            _dropRing.Width = _dropRing.Height = (t.RingRadius + 6) * 2;
            PlaceCentered(_dropRing, rc.X, rc.Y);
        }
        _dropGap.Visibility = t?.GapAngle != null ? Visibility.Visible : Visibility.Collapsed;
        if (t?.GapAngle is double ga)
        {
            var (x1, y1) = Polar(t.GapRadius - t.GapLength / 2, ga);
            var (x2, y2) = Polar(t.GapRadius + t.GapLength / 2, ga);
            _dropGap.X1 = x1; _dropGap.Y1 = y1; _dropGap.X2 = x2; _dropGap.Y2 = y2;
        }

        if (t == null || t.Hint.Length == 0)
        {
            _dropHint.Visibility = Visibility.Collapsed;
        }
        else
        {
            bool invalid = t.Kind == DropKind.Invalid;
            _dropHintText.Text = t.Hint;
            _dropHintText.Foreground = invalid ? ErrorText : TextMain;
            _dropHint.Background = invalid ? ErrorFill : TrailFill;
            _dropHint.Visibility = Visibility.Visible;
            _dropHint.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var size = _dropHint.DesiredSize;
            Place(_dropHint, p.X - size.Width / 2, p.Y + d.GhostRadius + 8);
        }
        SetDragPreview(t, d.Node);
    }

    /// <summary>
    /// 並べ替えの見本: 入る段から先の項目を1つずつよけさせ、動かす項目（薄く残した元の姿）を入る段へ動かす。
    /// 見本が無い（落とし先が別の場所・取り消し）ときは元に戻す。
    /// </summary>
    private void SetDragPreview(DropTarget? t, ItemNode? src)
    {
        foreach (var node in _items.Concat(_innerNodes)) node.DragShiftTarget = 0;
        if (t is { FromK: double ks, ToK: double kt } && src != null)
        {
            var nodes = t.InnerRing ? _innerNodes : _items;
            double pos = t.InnerRing ? _innerItemsPos : _outerPos;
            int n = nodes.Count;
            foreach (var node in nodes)
            {
                if (node == src) { node.DragShiftTarget = kt - ks; continue; }
                double k = Math.Round(RingOffset(node.Index, pos, n));
                if (kt > ks && k > ks && k <= kt) node.DragShiftTarget = -1;
                else if (kt < ks && k >= kt && k < ks) node.DragShiftTarget = 1;
            }
        }
        if (_items.Concat(_innerNodes).Any(x => x.DragShift != x.DragShiftTarget)) StartDragShiftAnimation();
    }

    private void StartDragShiftAnimation()
    {
        if (_dragShiftTimer == null)
        {
            _dragShiftTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
            _dragShiftTimer.Tick += (_, _) => StepDragShift();
        }
        if (!AnimationEnabled)
        {
            foreach (var node in _items.Concat(_innerNodes)) node.DragShift = node.DragShiftTarget;
            RelayoutRings();
            return;
        }
        _dragShiftTimer.Start();
    }

    private void StepDragShift()
    {
        bool moving = false;
        foreach (var node in _items.Concat(_innerNodes))
        {
            double diff = node.DragShiftTarget - node.DragShift;
            if (Math.Abs(diff) < 0.01) node.DragShift = node.DragShiftTarget;
            else { node.DragShift += diff * 0.3; moving = true; }
        }
        RelayoutRings();
        if (!moving) _dragShiftTimer?.Stop();
    }

    private void RelayoutRings()
    {
        LayoutOuter();
        if (InGroupMode) LayoutInnerItems();
    }

    /// <summary>見本のずれを消す（取り消し・落とせなかったとき）。</summary>
    private void ClearDragPreview(bool animate)
    {
        foreach (var node in _items.Concat(_innerNodes))
        {
            node.DragShiftTarget = 0;
            if (!animate) node.DragShift = 0;
        }
        if (animate) StartDragShiftAnimation();
        else
        {
            _dragShiftTimer?.Stop();
            RelayoutRings();
        }
    }

    private void HideDragVisuals(DragState d)
    {
        _dragLayer.Children.Remove(d.Ghost);
        _dropRing.Visibility = Visibility.Collapsed;
        _dropGap.Visibility = Visibility.Collapsed;
        _dropHint.Visibility = Visibility.Collapsed;
        if (d.Element is Border { Child: UIElement child }) child.Opacity = 1;
    }

    /// <summary>ドラッグを取り消す（Esc・メニューを閉じたときなど）。何も変更しない。</summary>
    private void CancelDrag()
    {
        _press = null;
        if (_drag is not { } d) return;
        _drag = null;
        HideDragVisuals(d);
        ClearDragPreview(animate: IsVisible);
        if (d.Element.IsMouseCaptured) d.Element.ReleaseMouseCapture();
    }

    // =====================================================================
    // 落とし先の判定
    // =====================================================================

    private static double AngleOf(Point p) => Mod(Math.Atan2(p.X - Center, -(p.Y - Center)) * 180 / Math.PI, 360);

    private static double DistanceFromCenter(Point p) => Math.Sqrt((p.X - Center) * (p.X - Center) + (p.Y - Center) * (p.Y - Center));

    private static bool Hit(Border shell, double radius, Point p)
    {
        var c = ShellCenter(shell, radius);
        return (p - c).LengthSquared <= (radius + 4) * (radius + 4);
    }

    /// <summary>グループの真ん中（「中へ」とみなす範囲）に入っているか。</summary>
    private static bool HitCore(Point center, double radius, Point p)
    {
        double r = radius * GroupIntoZone;
        return (p - center).LengthSquared <= r * r;
    }

    /// <summary>並べ替えの見本でずらす前の、リング上の本来の中心。</summary>
    private Point HomeCenter(ItemNode node, bool inner)
    {
        var (x, y) = inner
            ? Polar(InnerRadius, _groupAnchor + RingOffset(node.Index, _innerItemsPos, _innerNodes.Count) * SlotAngle)
            : Polar(OuterRadius, OuterAnchor + RingOffset(node.Index, _outerPos, _items.Count) * SlotAngle);
        return new Point(x, y);
    }

    private DropTarget? FindDropTarget(Point p)
    {
        var d = _drag!;
        if (DistanceFromCenter(p) <= HubRadius) return null;
        return d.Category != null ? FindCategoryDrop(p, d.Category) : FindItemDrop(p, d.Node!);
    }

    /// <summary>カテゴリ: 同じリングの別の方向へ（あれば入れ替え）。</summary>
    private DropTarget? FindCategoryDrop(Point p, CategoryNode src)
    {
        if (InGroupMode || Math.Abs(DistanceFromCenter(p) - InnerRadius) > CategoryRadius + 14) return null;
        int slot = Mod((int)Math.Round(NormalizeSigned(AngleOf(p) - _innerRotation) / SlotAngle), RingSlots);
        if (slot == src.Slot) return null;
        var other = _categories.FirstOrDefault(c => c.Slot == slot);
        var (x, y) = Polar(InnerRadius, slot * SlotAngle + _innerRotation);
        return new DropTarget
        {
            Kind = DropKind.CategorySlot, Slot = slot,
            Hint = other != null ? L.F("「{0}」と入れ替え", other.Category.Name) : L.T("この方向へ移動"),
            RingCenter = new Point(x, y), RingRadius = CategoryRadius,
        };
    }

    /// <summary>項目: グループ・カテゴリの上なら中へ、リングの上ならその位置へ。</summary>
    private DropTarget? FindItemDrop(Point p, ItemNode src)
    {
        if (_selected == null) return null;
        var catId = _selected.Category.Id;

        if (!InGroupMode)
        {
            foreach (var c in _categories)
            {
                if (!Hit(c.Shell, CategoryRadius, p)) continue;
                return IntoTarget(src, c.Category.Id, null, c.Category.Name, ShellCenter(c.Shell, CategoryRadius), CategoryRadius);
            }
        }
        // グループは真ん中に落としたときだけ「中へ」（縁は並べ替え。グループも並べ替えられるように）
        // （判定は見本でずらす前の、本来の位置で行う。近づくと見本でグループがよけて、中へ落とせなくなるため）
        foreach (var n in _innerNodes)
        {
            if (n == src || !n.IsGroup || !n.Shell.IsHitTestVisible) continue;
            var home = HomeCenter(n, inner: true);
            if (!HitCore(home, CategoryRadius, p)) continue;
            return IntoTarget(src, catId, n.Item.Id, n.DisplayName, home, CategoryRadius);
        }
        foreach (var n in _items)
        {
            if (n == src || !n.IsGroup || !n.Shell.IsHitTestVisible) continue;
            var home = HomeCenter(n, inner: false);
            if (!HitCore(home, ItemRadius, p)) continue;
            return IntoTarget(src, catId, n.Item.Id, n.DisplayName, home, ItemRadius);
        }

        double dist = DistanceFromCenter(p);
        if (InGroupMode && Math.Abs(dist - InnerRadius) <= CategoryRadius + 10)
            return InsertTarget(src, p, inner: true);
        if (OuterHasContainer && Math.Abs(dist - OuterRadius) <= ItemRadius + 18)
            return InsertTarget(src, p, inner: false);
        return null;
    }

    private DropTarget? IntoTarget(ItemNode src, string categoryId, string? groupId, string name, Point center, double radius)
    {
        // 今ある場所と同じなら何もしない
        if (src.Item.CategoryId == categoryId && src.Item.ParentId == groupId) return null;
        var error = ItemTree.CheckMove(_getSettings(), src.Item, categoryId, groupId);
        if (error != null) return new DropTarget { Kind = DropKind.Invalid, Hint = error.Short };
        return new DropTarget
        {
            Kind = DropKind.Into, CategoryId = categoryId, GroupId = groupId, PlaceName = name,
            Hint = groupId == null ? L.F("カテゴリ「{0}」へ移動", name) : L.F("グループ「{0}」の中へ", name),
            RingCenter = center, RingRadius = radius,
        };
    }

    /// <summary>リングの上: 指した向きに最も近い「項目と項目の間」へ入れる。</summary>
    private DropTarget? InsertTarget(ItemNode src, Point p, bool inner)
    {
        var nodes = inner ? _innerNodes : _items;
        double anchor = inner ? _groupAnchor : OuterAnchor;
        double pos = inner ? _innerItemsPos : _outerPos;
        double radius = inner ? InnerRadius : OuterRadius;
        string? groupId = inner ? InnerContainerId : OuterContainerId;
        if (FolderBrowser.IsFolderContainer(groupId))
            return new DropTarget { Kind = DropKind.Invalid, Hint = L.T("フォルダの中には置けません") };
        var catId = _selected!.Category.Id;
        int n = nodes.Count;

        bool sameContainer = src.Item.CategoryId == catId && src.Item.ParentId == groupId;
        if (!sameContainer)
        {
            var error = ItemTree.CheckMove(_getSettings(), src.Item, catId, groupId);
            if (error != null) return new DropTarget { Kind = DropKind.Invalid, Hint = error.Short };
        }

        double kp = NormalizeSigned(AngleOf(p) - anchor) / SlotAngle;
        // 9個以上のリングの継ぎ目（端と端の間）には、見えていない項目が並んでいる。ここに置くと見えない位置へ入るため置かせない
        if (n > RingSlots && (kp < RingWindow(n).KMin - 0.5 || kp > RingWindow(n).KMax + 0.5))
            return new DropTarget { Kind = DropKind.Invalid, Hint = L.T("ここには置けません（ホイールで回せます）") };
        if (sameContainer && nodes.Contains(src))
            return SlotTarget(src, nodes, kp, anchor, pos, radius, inner, catId, groupId);
        var visible = nodes
            .Where(x => x != src && x.Shell.IsHitTestVisible)
            .Select(x => (Node: x, K: RingOffset(x.Index, pos, n)))
            .OrderBy(t => t.K)
            .ToList();

        string? afterId = null, beforeId = null;
        double gapK;
        if (visible.Count == 0)
        {
            gapK = 0;
        }
        else
        {
            int prev = visible.FindLastIndex(t => t.K <= kp);
            if (prev >= 0)
            {
                afterId = visible[prev].Node.Item.Id;
                gapK = prev + 1 < visible.Count ? (visible[prev].K + visible[prev + 1].K) / 2 : visible[prev].K + 0.5;
            }
            else
            {
                beforeId = visible[0].Node.Item.Id;
                gapK = visible[0].K - 0.5;
            }
        }

        // 今と同じ位置なら目印だけ出さない
        if (sameContainer && IsSamePlace(src, nodes, afterId, beforeId)) return null;

        string place = PlaceLabel(catId, groupId);
        return new DropTarget
        {
            Kind = DropKind.Insert, CategoryId = catId, GroupId = groupId, AfterId = afterId, BeforeId = beforeId,
            Hint = sameContainer ? L.T("ここへ並べ替え") : L.F("「{0}」のここへ移動", place),
            GapAngle = anchor + gapK * SlotAngle, GapRadius = radius,
            GapLength = (inner ? CategoryRadius : ItemRadius) * 2 + 16, PlaceName = place,
        };
    }

    /// <summary>
    /// 同じリングでの並べ替え: 指した向きにいちばん近い段（項目の場所）へ入れる。その段にある項目から先は1つずつよける。
    /// 項目の真上に落とせば、その項目のいた場所に入る（どちら側の半分を指したかで結果が変わらない）。
    /// </summary>
    private DropTarget? SlotTarget(ItemNode src, List<ItemNode> nodes, double kp, double anchor, double pos, double radius,
        bool inner, string catId, string? groupId)
    {
        int n = nodes.Count;
        var (kMin, kMax) = RingWindow(n);
        double ks = Math.Round(RingOffset(src.Index, pos, n));
        double kt = Math.Clamp(Math.Round(kp), kMin, kMax);
        if (kt == ks) return null; // 今と同じ場所

        // 動かした後の並び: 自分を除いた項目を段の順に並べ、入る位置の前後の項目を決める
        var others = nodes.Where(x => x != src)
            .Select(x => (Node: x, K: Math.Round(RingOffset(x.Index, pos, n))))
            .OrderBy(t => t.K)
            .ToList();
        int index = others.Count(t => kt > ks ? t.K <= kt : t.K < kt);
        string? afterId = index > 0 ? others[index - 1].Node.Item.Id : null;
        string? beforeId = index == 0 && others.Count > 0 ? others[0].Node.Item.Id : null;

        var (x, y) = Polar(radius, anchor + kt * SlotAngle);
        return new DropTarget
        {
            Kind = DropKind.Insert, CategoryId = catId, GroupId = groupId, AfterId = afterId, BeforeId = beforeId,
            Hint = L.T("ここへ並べ替え"), PlaceName = PlaceLabel(catId, groupId),
            RingCenter = new Point(x, y), RingRadius = inner ? CategoryRadius : ItemRadius,
            FromK = ks, ToK = kt, InnerRing = inner,
        };
    }

    /// <summary>並べ替えても順番が変わらないか（自分のすぐ前・すぐ後ろの隙間）。</summary>
    private static bool IsSamePlace(ItemNode src, List<ItemNode> nodes, string? afterId, string? beforeId)
    {
        int n = nodes.Count;
        if (n <= 1) return true;
        var prev = nodes[Mod(src.Index - 1, n)].Item.Id;
        var next = nodes[Mod(src.Index + 1, n)].Item.Id;
        return (afterId != null && afterId == prev) || (beforeId != null && beforeId == next);
    }

    private string PlaceLabel(string categoryId, string? groupId)
    {
        var s = _getSettings();
        if (groupId != null) return s.Items.FirstOrDefault(i => i.Id == groupId)?.Name ?? "";
        return s.Categories.FirstOrDefault(c => c.Id == categoryId)?.Name ?? "";
    }

    // =====================================================================
    // 落とす
    // =====================================================================

    private void FinishDrag(Point p)
    {
        if (_drag is not { } d) return;
        _drag = null;
        _press = null;
        var target = FindDropTargetFor(d, p);
        HideDragVisuals(d);
        if (target == null || target.Kind == DropKind.Invalid)
        {
            ClearDragPreview(animate: true);
            if (target != null) ShowMessage(target.Hint, isError: false);
            return;
        }

        if (d.Category is { } cat)
        {
            var slots = _categories.ToDictionary(c => c.Category.Id, c => c.Slot);
            var other = _categories.FirstOrDefault(c => c.Slot == target.Slot);
            ApplyDrag(s =>
            {
                // 表示中の配置（無効・重複の Slot を補正したもの）をそのまま保存してから入れ替える
                foreach (var c in s.Categories)
                    if (slots.TryGetValue(c.Id, out var slot)) c.Slot = slot;
                var moved = s.Categories.First(c => c.Id == cat.Category.Id);
                if (other != null) s.Categories.First(c => c.Id == other.Category.Id).Slot = moved.Slot;
                moved.Slot = target.Slot;
                return null;
            }, cat.Category.Id, p, message: null);
            return;
        }

        var node = d.Node!;
        string? message = target.Kind == DropKind.Into || (target.Kind == DropKind.Insert && !SameContainer(node.Item, target))
            ? L.F("「{0}」を「{1}」へ移動しました。", node.DisplayName, target.PlaceName)
            : null;
        ApplyDrag(s => ItemTree.Move(s, node.Item.Id, target.CategoryId, target.GroupId, target.AfterId, target.BeforeId)?.Message,
            node.Item.Id, p, message);
    }

    private DropTarget? FindDropTargetFor(DragState d, Point p)
    {
        var saved = _drag;
        _drag = d;
        try { return FindDropTarget(p); }
        finally { _drag = saved; }
    }

    private static bool SameContainer(LaunchItem item, DropTarget t) => item.CategoryId == t.CategoryId && item.ParentId == t.GroupId;

    /// <summary>変更を保存し、今の表示（カテゴリ・階層・回転）を保ったまま作り直す。</summary>
    private void ApplyDrag(Func<AppSettings, string?> mutate, string movedId, Point dropPoint, string? message)
    {
        var current = _getSettings();
        var next = SettingsStore.Clone(current);
        var error = mutate(next);
        if (error != null)
        {
            ShowMessage(error, isError: false);
            return;
        }
        ItemTree.Normalize(next);
        if (PlacementKey(next) == PlacementKey(current)) // 何も変わらない
        {
            ClearDragPreview(animate: true);
            return;
        }
        error = _applySettings(next);
        if (error != null)
        {
            ClearDragPreview(animate: true);
            ShowMessage(error);
            return;
        }
        RefreshAfterDrag(movedId, dropPoint);
        if (message != null) ShowMessage(message, isError: false);
    }

    private static string PlacementKey(AppSettings s) =>
        string.Join(";", s.Items.OrderBy(i => i.Id, StringComparer.Ordinal).Select(i => $"{i.Id}|{i.CategoryId}|{i.ParentId}|{i.Order}"))
        + "#" + string.Join(";", s.Categories.OrderBy(c => c.Id, StringComparer.Ordinal).Select(c => $"{c.Id}|{c.Slot}"));

    /// <summary>
    /// 作り直し。開いているカテゴリ・グループと、リングの回転はそのまま保ち、
    /// 動いた項目は元の位置（落とした位置）から新しい位置へすっと動かす。
    /// </summary>
    private void RefreshAfterDrag(string movedId, Point dropPoint)
    {
        BuildHomeNodes();
        var old = CapturePositions();
        var settings = _getSettings();
        var byId = settings.Items.GroupBy(i => i.Id).ToDictionary(g => g.Key, g => g.First());
        string? catId = _selected?.Category.Id;

        // 回転を保つための基準（動かした項目以外で、基準の向きに最も近いもの）
        // （並べ替えの見本でずらした項目は、ずらした後の段を基準にする。落とした後の並びと見本の見た目がそろうように）
        var outerRef = _items.Where(x => x.Item.Id != movedId)
            .Select(x => (Id: x.Item.Id, K: RingOffset(x.Index, _outerPos, _items.Count) + x.DragShiftTarget))
            .OrderBy(t => Math.Abs(t.K)).Select(t => ((string Id, double K)?)t).FirstOrDefault();
        var innerRef = _innerNodes.Where(x => x.Item.Id != movedId)
            .Select(x => (Id: x.Item.Id, K: RingOffset(x.Index, _innerItemsPos, _innerNodes.Count) + x.DragShiftTarget))
            .OrderBy(t => Math.Abs(t.K)).Select(t => ((string Id, double K)?)t).FirstOrDefault();
        _dragShiftTimer?.Stop();

        BuildCategoryNodes(settings);
        _selected = catId == null ? null : _categories.FirstOrDefault(c => c.Category.Id == catId);
        if (_selected == null)
        {
            GoHome();
            return;
        }

        if (InGroupMode)
        {
            // 開いている階層のつながりが崩れた（開いていたグループを別のグループへ入れた）ときは、移動先の中を開き直す
            bool valid = byId.TryGetValue(_innerSelected!.Id, out var sel) && sel.CategoryId == catId;
            string? parent = null;
            var frames = new List<InnerFrame>();
            foreach (var f in _innerPath)
            {
                if (!valid) break;
                valid = byId.TryGetValue(f.Item.Id, out var fi) && fi.Type == ItemType.Group && fi.CategoryId == catId && fi.ParentId == parent;
                if (valid) frames.Add(f with { Item = fi! });
                parent = f.Item.Id;
            }
            valid = valid && sel!.ParentId == parent;
            if (!valid)
            {
                var moved = byId.GetValueOrDefault(movedId);
                RebuildAfterEdit(catId, moved?.ParentId);
                return;
            }
            _innerPath.Clear();
            _innerPath.AddRange(frames);
            _innerSelected = sel;
            BuildInnerItemNodes(_selected.Category, InnerContainerId);
            if (innerRef is { } iref && _innerNodes.FindIndex(x => x.Item.Id == iref.Id) is var ii and >= 0)
                _innerCenter = (int)Math.Round(ii - iref.K);
            _innerItemsTween.Jump(_innerCenter);
        }

        BuildItemNodes(_selected.Category);
        if (outerRef is { } oref && _items.FindIndex(x => x.Item.Id == oref.Id) is var oi and >= 0)
        {
            _outerCenter = (int)Math.Round(oi - oref.K);
            _outerTween.Jump(_outerCenter);
        }
        if (_level == Level.Item && _items.Count == 0) _level = Level.Category;
        RefreshFocus();
        AnimateFromOld(old, movedId, dropPoint);
    }

    private Dictionary<string, Point> CapturePositions()
    {
        var map = new Dictionary<string, Point>();
        foreach (var c in _categories) map["c:" + c.Category.Id] = new Point(Canvas.GetLeft(c.Shell), Canvas.GetTop(c.Shell));
        foreach (var n in _innerNodes) map["i:" + n.Item.Id] = new Point(Canvas.GetLeft(n.Shell), Canvas.GetTop(n.Shell));
        foreach (var n in _items)
        {
            map["o:" + n.Item.Id] = new Point(Canvas.GetLeft(n.Shell), Canvas.GetTop(n.Shell));
            map["l:" + n.Item.Id] = new Point(Canvas.GetLeft(n.LabelHost), Canvas.GetTop(n.LabelHost));
        }
        return map;
    }

    private void AnimateFromOld(Dictionary<string, Point> old, string movedId, Point drop)
    {
        if (!AnimationEnabled) return;
        foreach (var c in _categories)
        {
            var from = c.Category.Id == movedId ? drop - new Vector(CategoryRadius, CategoryRadius) : old.GetValueOrDefault("c:" + c.Category.Id, new Point(double.NaN, 0));
            SlideFrom(c.Shell, from);
        }
        foreach (var n in _innerNodes)
        {
            var from = n.Item.Id == movedId ? drop - new Vector(CategoryRadius, CategoryRadius) : old.GetValueOrDefault("i:" + n.Item.Id, new Point(double.NaN, 0));
            SlideFrom(n.Shell, from);
        }
        foreach (var n in _items)
        {
            if (n.Item.Id == movedId)
            {
                SlideFrom(n.Shell, drop - new Vector(ItemRadius, ItemRadius));
                continue;
            }
            SlideFrom(n.Shell, old.GetValueOrDefault("o:" + n.Item.Id, new Point(double.NaN, 0)));
            SlideFrom(n.LabelHost, old.GetValueOrDefault("l:" + n.Item.Id, new Point(double.NaN, 0)));
        }
    }

    private static void SlideFrom(UIElement e, Point from)
    {
        if (double.IsNaN(from.X)) return;
        double toX = Canvas.GetLeft(e), toY = Canvas.GetTop(e);
        if (double.IsNaN(toX) || double.IsNaN(toY)) return;
        if (Math.Abs(toX - from.X) < 0.5 && Math.Abs(toY - from.Y) < 0.5) return;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = new Duration(TimeSpan.FromMilliseconds(DragSettleMs));
        e.BeginAnimation(Canvas.LeftProperty, new DoubleAnimation(from.X, toX, duration) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
        e.BeginAnimation(Canvas.TopProperty, new DoubleAnimation(from.Y, toY, duration) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
    }
}
