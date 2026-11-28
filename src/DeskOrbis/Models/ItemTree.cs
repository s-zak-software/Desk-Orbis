using System;
using System.Collections.Generic;
using System.Linq;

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

    public static string GroupDepthMessage => $"グループの中に作れるグループは {MaxGroupDepth} 段までです。";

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
        var ids = s.Items.ToDictionary(i => i.Id, i => i);
        s.Items.RemoveAll(i => i.Type == ItemType.Link &&
            !(ids.TryGetValue(i.LinkTargetId ?? "", out var t) && IsLaunchable(t)));

        var groups = GroupIndex(s);
        foreach (var i in s.Items)
        {
            if (i.ParentId != null && (!groups.TryGetValue(i.ParentId, out var g) || g.CategoryId != i.CategoryId || g.Id == i.Id))
                i.ParentId = null;
        }

        foreach (var bucket in s.Items.GroupBy(i => (i.CategoryId, i.ParentId)))
        {
            int n = 0;
            foreach (var i in bucket.OrderBy(i => i.Order)) i.Order = n++;
        }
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
