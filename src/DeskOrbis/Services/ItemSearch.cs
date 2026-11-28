using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DeskOrbis.Models;

namespace DeskOrbis.Services;

public sealed record SearchResult(LaunchItem Item, Category Category, int Score);

/// <summary>
/// 登録項目の検索（F10）。名前・パス（URL）・カテゴリ名を対象に、
/// 大文字小文字／ひらがなカタカナ／全角半角を区別せず探す。空白区切りは AND。
/// </summary>
public static class ItemSearch
{
    private static readonly CompareInfo Compare = CultureInfo.GetCultureInfo("ja-JP").CompareInfo;
    private const CompareOptions Options =
        CompareOptions.IgnoreCase | CompareOptions.IgnoreKanaType | CompareOptions.IgnoreWidth;

    public static List<SearchResult> Search(AppSettings settings, string query)
    {
        var terms = (query ?? "").Split(new[] { ' ', '　', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        if (terms.Length == 0) return new List<SearchResult>();

        var categories = settings.Categories.ToDictionary(c => c.Id);
        var results = new List<SearchResult>();

        foreach (var item in settings.Items)
        {
            if (!item.Enabled || !categories.TryGetValue(item.CategoryId, out var category)) continue;

            int score = 0;
            foreach (var term in terms)
            {
                int s = ScoreTerm(item, category, term);
                if (s == 0)
                {
                    score = 0;
                    break;
                }
                score += s;
            }
            if (score > 0) results.Add(new SearchResult(item, category, score));
        }

        return results
            .OrderByDescending(r => r.Score)
            .ThenBy(r => r.Category.Slot)
            .ThenBy(r => r.Item.Order)
            .ToList();
    }

    /// <summary>名前の先頭一致 ＞ 名前の部分一致 ＞ カテゴリ名 ＞ パス・URL。一致しなければ 0。</summary>
    private static int ScoreTerm(LaunchItem item, Category category, string term)
    {
        int i = Compare.IndexOf(item.Name, term, Options);
        if (i == 0) return 100;
        if (i > 0) return 60;
        if (Compare.IndexOf(category.Name, term, Options) >= 0) return 30;
        if (Compare.IndexOf(item.Target ?? "", term, Options) >= 0) return 20;
        return 0;
    }
}
