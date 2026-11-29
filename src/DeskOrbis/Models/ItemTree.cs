using System;
using System.Collections.Generic;
using System.Linq;
using DeskOrbis.Localization;

namespace DeskOrbis.Models;

/// <summary>「まとまり」＝カテゴリの直下、またはグループの中。</summary>
public sealed record Container(string CategoryId, string? GroupId, string Label);

/// <summary>
/// カテゴリ・グループ・リンクの関係を扱う。
/// - 項目は CategoryId のカテゴリに属し、ParentId があればそのグループの中にある。
/// - リンクは LinkTargetId の項目（グループ・リンク以外）として振る舞う。
/// </summary>
public static class ItemTree
{
    public const string GroupGlyph = "";
    public const string PathSeparator = " › ";

    /// <summary>グループの入れ子の上限（リングとしては カテゴリ＋中身＋グループ3段 ＝ 最大5段）。</summary>
    public const int MaxGroupDepth = 3;

    public static string GroupDepthMessage => L.F("グループの中に作れるグループは {0} 段までです。", MaxGroupDepth);

    /// <summary>まとまりの深さ（カテゴリ直下 = 0、グループの中 = そのグループまでの段数）。</summary>
    public static int Depth(AppSettings s, string? groupId)
    {
        if (groupId == null) return 0;
        var g = s.Items.FirstOrDefault(i => i.Id == groupId && i.Type == ItemType.Group);
        return g == null ? 0 : Ancestors(s, g).Count;
    }

    public static bool IsLaunchable(LaunchItem item) => item.Type is not (ItemType.Group or ItemType.Link);

    /// <summary>まとまりの直下にある項目（並び順）。存在しないグループを指す項目はカテゴリ直下として扱う。</summary>
    public static List<LaunchItem> Children(AppSettings s, string categoryId, string? groupId, bool enabledOnly = false)
    {
        var groups = GroupIndex(s);
        return s.Items
            .Where(i => i.CategoryId == categoryId && EffectiveParent(i, groups) == groupId)
            .Where(i => !enabledOnly || i.Enabled)
            .OrderBy(i => i.Order)
            .ToList();
    }

    /// <summary>リンクを参照先に置き換える。参照先が無い（または不正な）リンクは null。</summary>
    public static LaunchItem? Resolve(AppSettings s, LaunchItem item)
    {
        if (item.Type != ItemType.Link) return item;
        var target = s.Items.FirstOrDefault(i => i.Id == item.LinkTargetId);
        return target != null && IsLaunchable(target) ? target : null;
    }

    /// <summary>グループの親をたどった一覧（外側から順）。自身を含む。</summary>
    public static List<LaunchItem> Ancestors(AppSettings s, LaunchItem group)
    {
        var groups = GroupIndex(s);
        var chain = new List<LaunchItem>();
        var seen = new HashSet<string>();
        LaunchItem? cur = group;
        while (cur != null && seen.Add(cur.Id))
        {
            chain.Insert(0, cur);
            var parent = EffectiveParent(cur, groups);
            cur = parent != null && groups.TryGetValue(parent, out var g) ? g : null;
        }
        return chain;
    }

    /// <summary>項目のある場所の表示名。例: 「仕事 › 日常業務」。</summary>
    public static string LocationLabel(AppSettings s, LaunchItem item)
    {
        var category = s.Categories.FirstOrDefault(c => c.Id == item.CategoryId)?.Name ?? "";
        var groups = GroupIndex(s);
        var parent = EffectiveParent(item, groups);
        if (parent == null || !groups.TryGetValue(parent, out var g)) return category;
        return category + PathSeparator + string.Join(PathSeparator, Ancestors(s, g).Select(a => a.Name));
    }

    /// <summary>すべてのまとまり（カテゴリ直下とグループ）。exclude の中（自身とその中身）は除く。</summary>
    public static List<Container> Containers(AppSettings s, LaunchItem? exclude = null)
    {
        var excluded = exclude?.Type == ItemType.Group
            ? Descendants(s, exclude).Select(i => i.Id).Append(exclude.Id).ToHashSet()
            : new HashSet<string>();
        var list = new List<Container>();
        foreach (var c in s.Categories.OrderBy(c => c.Slot))
        {
            list.Add(new Container(c.Id, null, c.Name));
            AddGroups(s, c, null, c.Name, excluded, list);
        }
        return list;
    }

    private static void AddGroups(AppSettings s, Category c, string? parentId, string prefix, HashSet<string> excluded, List<Container> list)
    {
        foreach (var g in Children(s, c.Id, parentId).Where(i => i.Type == ItemType.Group && !excluded.Contains(i.Id)))
        {
            var label = prefix + PathSeparator + g.Name;
            list.Add(new Container(c.Id, g.Id, label));
            AddGroups(s, c, g.Id, label, excluded, list);
        }
    }

    /// <summary>グループの中身（入れ子を含む）。</summary>
    public static List<LaunchItem> Descendants(AppSettings s, LaunchItem group)
    {
        var result = new List<LaunchItem>();
        var stack = new Stack<string>();
        stack.Push(group.Id);
        var seen = new HashSet<string> { group.Id };
        while (stack.Count > 0)
        {
            var id = stack.Pop();
            foreach (var child in s.Items.Where(i => i.ParentId == id && i.CategoryId == group.CategoryId))
            {
                if (!seen.Add(child.Id)) continue;
                result.Add(child);
                if (child.Type == ItemType.Group) stack.Push(child.Id);
            }
        }
        return result;
    }

    /// <summary>
    /// 項目を削除する。グループなら中身も、削除した項目を参照するリンクも消す。
    /// 戻り値は（中身の件数, リンクの件数）。
    /// </summary>
    public static (int Contents, int Links) Delete(AppSettings s, LaunchItem item)
    {
        var removed = new HashSet<string> { item.Id };
        if (item.Type == ItemType.Group)
            foreach (var d in Descendants(s, item)) removed.Add(d.Id);
        int contents = removed.Count - 1;

        var links = s.Items.Where(i => i.Type == ItemType.Link && !removed.Contains(i.Id) && removed.Contains(i.LinkTargetId ?? "")).ToList();
        foreach (var l in links) removed.Add(l.Id);

        s.Items.RemoveAll(i => removed.Contains(i.Id));
        return (contents, links.Count);
    }

    /// <summary>削除した場合に一緒に消える件数（確認メッセージ用）。</summary>
    public static (int Contents, int Links) CountDeletion(AppSettings s, LaunchItem item)
    {
        var copy = new AppSettings { Items = s.Items.ToList(), Categories = s.Categories };
        return Delete(copy, item);
    }

    /// <summary>
    /// 整合性を保つ: 参照先の無いリンクを消し、存在しない（または別カテゴリの）グループを指す項目はカテゴリ直下へ。
    /// 並び順はまとまりごとに 0 からの連番にする。
    /// </summary>
    public static void Normalize(AppSettings s)
    {
        var ids = s.Items.GroupBy(i => i.Id).ToDictionary(g => g.Key, g => g.First());
        s.Items.RemoveAll(i => i.Type == ItemType.Link &&
            !(ids.TryGetValue(i.LinkTargetId ?? "", out var t) && IsLaunchable(t)));

        var groups = GroupIndex(s);
        foreach (var i in s.Items)
        {
            if (i.ParentId != null && (!groups.TryGetValue(i.ParentId, out var g) || g.CategoryId != i.CategoryId || g.Id == i.Id))
                i.ParentId = null;
        }

        // グループの循環（A の中に B、B の中に A）を断つ。どのリングにも出ず、中身に辿り着けなくなるため
        foreach (var g in groups.Values)
        {
            var seen = new HashSet<string>();
            var cur = g;
            while (cur.ParentId != null && seen.Add(cur.Id))
            {
                if (!groups.TryGetValue(cur.ParentId, out var parent)) break;
                if (parent.Id == g.Id)
                {
                    g.ParentId = null; // 循環の入口をカテゴリの直下へ
                    break;
                }
                cur = parent;
            }
        }

        foreach (var bucket in s.Items.GroupBy(i => (i.CategoryId, i.ParentId)))
        {
            int n = 0;
            foreach (var i in bucket.OrderBy(i => i.Order)) i.Order = n++;
        }
    }

    /// <summary>移動できない理由。Short はドラッグ中の短い表示用。</summary>
    public sealed record MoveError(string Message, string Short);

    /// <summary>項目をまとまり（カテゴリ直下・グループ）へ移せるか。移せるなら null。</summary>
    public static MoveError? CheckMove(AppSettings s, LaunchItem item, string categoryId, string? groupId)
    {
        var self = s.Items.FirstOrDefault(i => i.Id == item.Id);
        if (self == null) return new MoveError(L.T("項目が見つかりません。"), L.T("移動できません"));
        if (!s.Categories.Any(c => c.Id == categoryId)) return new MoveError(L.T("移動先のカテゴリが見つかりません。"), L.T("移動できません"));

        if (self.Type == ItemType.Group)
        {
            if (groupId != null && (groupId == self.Id || Descendants(s, self).Any(d => d.Id == groupId)))
                return new MoveError(L.T("グループを、そのグループ自身の中へは移動できません。"), L.T("自分の中へは移せません"));
            if (Depth(s, groupId) + Height(s, self) > MaxGroupDepth)
                return new MoveError(GroupDepthMessage, L.F("グループは {0} 段までです", MaxGroupDepth));
        }
        else
        {
            bool sameContainer = self.CategoryId == categoryId && self.ParentId == groupId;
            var launchId = self.Type == ItemType.Link ? self.LinkTargetId : self.Id;
            if (!sameContainer && Children(s, categoryId, groupId).Any(i =>
                    i.Id != self.Id && (i.Id == launchId || (i.Type == ItemType.Link && i.LinkTargetId == launchId))))
            {
                var name = Resolve(s, self)?.Name ?? self.Name;
                return new MoveError(L.F("移動先には、すでに「{0}」があります。", name), L.T("すでにあります"));
            }
        }
        return null;
    }

    /// <summary>
    /// 項目をまとまりへ移し、afterId の後ろ（または beforeId の前、どちらも無ければ末尾）に並べる。
    /// グループを別のカテゴリへ移すときは中身も一緒に移す。
    /// </summary>
    public static MoveError? Move(AppSettings s, string itemId, string categoryId, string? groupId, string? afterId = null, string? beforeId = null)
    {
        var item = s.Items.FirstOrDefault(i => i.Id == itemId);
        if (item == null) return new MoveError(L.T("項目が見つかりません。"), L.T("移動できません"));
        var error = CheckMove(s, item, categoryId, groupId);
        if (error != null) return error;

        if (item.Type == ItemType.Group && item.CategoryId != categoryId)
            foreach (var d in Descendants(s, item)) d.CategoryId = categoryId;

        var siblings = Children(s, categoryId, groupId).Where(i => i.Id != item.Id).ToList();
        int index = siblings.Count;
        if (afterId != null && siblings.FindIndex(i => i.Id == afterId) is var a and >= 0) index = a + 1;
        else if (beforeId != null && siblings.FindIndex(i => i.Id == beforeId) is var b and >= 0) index = b;

        item.CategoryId = categoryId;
        item.ParentId = groupId;
        siblings.Insert(index, item);
        for (int n = 0; n < siblings.Count; n++) siblings[n].Order = n;
        return null;
    }

    /// <summary>グループの高さ（中にグループが無ければ 1）。</summary>
    private static int Height(AppSettings s, LaunchItem group, HashSet<string>? seen = null)
    {
        seen ??= new HashSet<string>();
        if (!seen.Add(group.Id)) return 0; // 循環していても止まるように
        int max = 0;
        foreach (var child in s.Items.Where(i => i.ParentId == group.Id && i.CategoryId == group.CategoryId && i.Type == ItemType.Group && i.Id != group.Id))
            max = Math.Max(max, Height(s, child, seen));
        return max + 1;
    }

    public static int NextOrder(AppSettings s, string categoryId, string? groupId) =>
        Children(s, categoryId, groupId).Select(i => i.Order + 1).DefaultIfEmpty(0).Max();

    private static Dictionary<string, LaunchItem> GroupIndex(AppSettings s) =>
        s.Items.Where(i => i.Type == ItemType.Group).GroupBy(i => i.Id).ToDictionary(g => g.Key, g => g.First());

    private static string? EffectiveParent(LaunchItem item, Dictionary<string, LaunchItem> groups) =>
        item.ParentId != null && groups.TryGetValue(item.ParentId, out var g) && g.CategoryId == item.CategoryId && g.Id != item.Id
            ? item.ParentId
            : null;
}
