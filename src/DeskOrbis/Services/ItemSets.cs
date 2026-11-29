using System;
using System.Collections.Generic;
using System.Linq;
using DeskOrbis.Models;
using DeskOrbis.Localization;

namespace DeskOrbis.Services;

/// <summary>新しい項目セットの中身の作り方。</summary>
public enum NewItemSetContent
{
    /// <summary>今のセットのカテゴリと項目をそのまま複製する。</summary>
    CopyAll,
    /// <summary>カテゴリ（名前・アイコン・方向）だけ複製し、項目は空にする。</summary>
    CopyCategories,
    /// <summary>カテゴリも項目も空。</summary>
    Empty,
}

/// <summary>
/// 項目セット（仕事用・自宅用など、リングに並べるカテゴリと項目の組）の切り替え・作成・名前の変更・削除。
/// 使っているセットの中身は AppSettings.Categories / Items にそのまま置き、ほかのセットは OtherItemSets に控える。
/// 一覧の並び順は「ほかのセットの並びに、使っているセットを ActiveItemSetIndex の位置へ差し込んだもの」。
/// どの操作も元の設定は変えず、新しい設定（複製）を返す。
/// </summary>
public static class ItemSets
{
    public static string DefaultName => L.T("メイン");
    public const int MaxNameLength = 30;

    /// <summary>一覧（表示順）と、使っているセットの位置。</summary>
    public static (List<string> Names, int Active) List(AppSettings s)
    {
        var names = s.OtherItemSets.Select(x => x.Name).ToList();
        int active = Math.Clamp(s.ActiveItemSetIndex, 0, names.Count);
        names.Insert(active, s.ActiveItemSet);
        return (names, active);
    }

    /// <summary>名前として使えるか。使えなければ理由を返す。</summary>
    public static string? ValidateName(AppSettings s, string name, string? exceptCurrent = null)
    {
        name = name.Trim();
        if (name.Length == 0) return L.T("名前を入力してください。");
        if (name.Length > MaxNameLength) return L.F("名前は {0} 文字までにしてください。", MaxNameLength);
        var (names, _) = List(s);
        if (names.Any(n => n != exceptCurrent && string.Equals(n, name, StringComparison.CurrentCultureIgnoreCase)))
            return L.F("「{0}」という項目セットはもうあります。別の名前にしてください。", name);
        return null;
    }

    /// <summary>表示順で index 番目のセットに切り替える。</summary>
    public static AppSettings SwitchTo(AppSettings current, int index)
    {
        var s = SettingsStore.Clone(current);
        var (names, active) = List(s);
        if (index == active || index < 0 || index >= names.Count) return s;

        int k = index > active ? index - 1 : index; // ほかのセットの一覧での位置
        var target = s.OtherItemSets[k];
        s.OtherItemSets.RemoveAt(k);
        s.OtherItemSets.Insert(Math.Clamp(active, 0, s.OtherItemSets.Count),
            new ItemSet { Name = s.ActiveItemSet, Categories = s.Categories, Items = s.Items });
        s.ActiveItemSet = target.Name;
        s.Categories = target.Categories;
        s.Items = target.Items;
        s.ActiveItemSetIndex = index;
        return s;
    }

    /// <summary>新しいセットを今のセットのすぐ後ろに作り、そのセットに切り替える。</summary>
    public static AppSettings Create(AppSettings current, string name, NewItemSetContent content)
    {
        var s = SettingsStore.Clone(current);
        var copy = SettingsStore.Clone(current); // 中身の複製用
        var set = new ItemSet { Name = name.Trim() };
        switch (content)
        {
            case NewItemSetContent.CopyAll:
                set.Categories = copy.Categories;
                set.Items = copy.Items;
                break;
            case NewItemSetContent.CopyCategories:
                set.Categories = copy.Categories;
                break;
        }
        var (_, active) = List(s);
        s.ActiveItemSetIndex = active;
        // ほかのセットの一覧で active の位置に差し込むと、表示順では今のセットのすぐ後ろ（active + 1）になる
        s.OtherItemSets.Insert(Math.Clamp(active, 0, s.OtherItemSets.Count), set);
        return SwitchTo(s, active + 1);
    }

    /// <summary>使っているセットの名前を変える。</summary>
    public static AppSettings RenameActive(AppSettings current, string name)
    {
        var s = SettingsStore.Clone(current);
        s.ActiveItemSet = name.Trim();
        return s;
    }

    /// <summary>使っているセットを削除し、一覧で隣のセットに切り替える（最後の1つは削除できない）。</summary>
    public static AppSettings DeleteActive(AppSettings current)
    {
        var s = SettingsStore.Clone(current);
        if (s.OtherItemSets.Count == 0) return s;
        var (_, active) = List(s);
        int k = Math.Min(active, s.OtherItemSets.Count - 1); // 表示順で次（末尾なら前）のセット
        var target = s.OtherItemSets[k];
        s.OtherItemSets.RemoveAt(k);
        s.ActiveItemSet = target.Name;
        s.Categories = target.Categories;
        s.Items = target.Items;
        s.ActiveItemSetIndex = k;
        return s;
    }

    /// <summary>
    /// 読み込んだ設定の補正: 名前の空・重複、null の一覧、各セットの中身（Id・並び順・グループの整合性）。
    /// SettingsStore.Sanitize から呼ぶ。
    /// </summary>
    public static void Sanitize(AppSettings s, Action<AppSettings> sanitizeContent)
    {
        s.OtherItemSets ??= new();
        s.OtherItemSets.RemoveAll(x => x == null);
        s.ActiveItemSet = string.IsNullOrWhiteSpace(s.ActiveItemSet) ? DefaultName : s.ActiveItemSet.Trim();
        var used = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase) { s.ActiveItemSet };
        foreach (var set in s.OtherItemSets)
        {
            var name = string.IsNullOrWhiteSpace(set.Name) ? L.T("セット") : set.Name.Trim();
            string unique = name;
            for (int n = 2; !used.Add(unique); n++) unique = $"{name} ({n})";
            set.Name = unique;

            // 中身は、使っているセットと同じ方法で補正する
            var temp = new AppSettings { Categories = set.Categories ?? new(), Items = set.Items ?? new() };
            sanitizeContent(temp);
            set.Categories = temp.Categories;
            set.Items = temp.Items;
        }
        s.ActiveItemSetIndex = Math.Clamp(s.ActiveItemSetIndex, 0, s.OtherItemSets.Count);
    }
}
