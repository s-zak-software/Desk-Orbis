using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DeskOrbis.Models;

namespace DeskOrbis.Services;

/// <param name="Location">項目のある場所（例: 仕事 › 日常業務）。</param>
public sealed record SearchResult(LaunchItem Item, Category Category, string Location, int Score);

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

        var categories = settings.Categories.GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First());
        var results = new List<SearchResult>();

        foreach (var item in settings.Items)
        {
            // グループそのものとリンク（参照先と重複する）は対象外
            if (!item.Enabled || !ItemTree.IsLaunchable(item) || !categories.TryGetValue(item.CategoryId, out var category)) continue;

            var location = ItemTree.LocationLabel(settings, item);
            int score = 0;
            foreach (var term in terms)
            {
                int s = ScoreTerm(item, location, term);
                if (s == 0)
                {
                    score = 0;
                    break;
                }
                score += s;
            }
            if (score > 0) results.Add(new SearchResult(item, category, location, score));
        }

        return results
            .OrderByDescending(r => r.Score)
            .ThenBy(r => r.Category.Slot)
            .ThenBy(r => r.Item.Order)
            .ToList();
    }

    /// <summary>
    /// スタートメニューのアプリを名前で探す（登録項目と同じ比べ方）。skipNames の名前（登録済み）は除く。
    /// </summary>
    public static List<CatalogApp> SearchApps(IEnumerable<CatalogApp> apps, string query, ISet<string> skipNames, int max)
    {
        var terms = (query ?? "").Split(new[] { ' ', '　', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        if (terms.Length == 0) return new List<CatalogApp>();
        var results = new List<(CatalogApp App, int Score)>();
        foreach (var app in apps)
        {
            if (skipNames.Contains(app.Name)) continue;
            int score = 0;
            foreach (var term in terms)
            {
                int i = Compare.IndexOf(app.Name, term, Options);
                // 名前の先頭一致 ＞ 名前の部分一致 ＞ 内部名（英語名・実行ファイル名。例: 電卓 = Microsoft.WindowsCalculator）
                int s = i == 0 ? 100 : i > 0 ? 60 : Compare.IndexOf(app.ParsingName, term, Options) >= 0 ? 20 : 0;
                if (s == 0)
                {
                    score = 0;
                    break;
                }
                score += s;
            }
            if (score > 0) results.Add((app, score));
        }
        return results.OrderByDescending(r => r.Score).ThenBy(r => r.App.Name.Length).Take(max).Select(r => r.App).ToList();
    }

    /// <summary>名前の先頭一致 ＞ 名前の部分一致 ＞ 場所（カテゴリ名・グループ名） ＞ パス・URL。一致しなければ 0。</summary>
    private static int ScoreTerm(LaunchItem item, string location, string term)
    {
        int i = Compare.IndexOf(item.Name, term, Options);
        if (i == 0) return 100;
        if (i > 0) return 60;
        if (Compare.IndexOf(location, term, Options) >= 0) return 30;
        if (Compare.IndexOf(item.Target ?? "", term, Options) >= 0) return 20;
        return 0;
    }
}
