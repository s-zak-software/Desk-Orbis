using System;
using System.Globalization;
using System.Linq;
using System.Text;
using DeskOrbis.Localization;

namespace DeskOrbis.Services;

/// <summary>
/// 検索欄に打った文字への「その場の答え」: 計算（1280*1.1 → 1408）と、頭文字での Web 検索（g 東京 天気）。
/// </summary>
public static class QuickAnswers
{
    /// <summary>Web 検索の行: 表示名・ブラウザで開く URL。</summary>
    public sealed record WebSearch(string Label, string Url);

    /// <summary>頭文字 → 検索先（表示名・URL の作り方）。</summary>
    private static readonly (char Key, Func<string> Site, Func<string, string> Url)[] Sites =
    {
        ('g', () => "Google", q => "https://www.google.com/search?q=" + Uri.EscapeDataString(q)),
        ('y', () => "YouTube", q => "https://www.youtube.com/results?search_query=" + Uri.EscapeDataString(q)),
        ('t', () => L.T("Google 翻訳"), TranslateUrl),
        ('w', () => "Wikipedia", q => $"https://{WikiLang()}.wikipedia.org/w/index.php?search=" + Uri.EscapeDataString(q)),
        ('m', () => L.T("Google マップ"), q => "https://www.google.com/maps/search/" + Uri.EscapeDataString(q)),
    };

    /// <summary>「g 東京 天気」のように、頭文字＋空白で始まる入力なら、その検索先での検索。</summary>
    public static WebSearch? PrefixedSearch(string input)
    {
        var s = Normalize(input).TrimStart();
        if (s.Length < 3 || s[1] != ' ') return null;
        var query = s[2..].Trim();
        if (query.Length == 0) return null;
        char key = char.ToLowerInvariant(s[0]);
        foreach (var (k, site, url) in Sites)
            if (k == key) return new WebSearch(L.F("{0} で「{1}」を検索", site(), query), url(query));
        return null;
    }

    /// <summary>何も見つからなかったときの Google 検索。</summary>
    public static WebSearch GoogleSearch(string input)
    {
        var query = input.Trim();
        return new WebSearch(L.F("{0} で「{1}」を検索", "Google", query), Sites[0].Url(query));
    }

    private static string TranslateUrl(string q)
    {
        // 日本語で使っているとき: 日本語の文は英語へ、ほかの言語の文は日本語へ。ほかの表示言語では、その言語へ
        string target = L.IsJapanese ? (q.Any(IsJapaneseChar) ? "en" : "ja") : GoogleLang();
        return $"https://translate.google.com/?sl=auto&tl={target}&text={Uri.EscapeDataString(q)}&op=translate";
    }

    private static bool IsJapaneseChar(char c) =>
        c is >= '぀' and <= 'ヿ' or >= '一' and <= '鿿' or >= 'ｦ' and <= 'ﾟ';

    private static string GoogleLang() => L.Current switch
    {
        "zh-Hans" => "zh-CN",
        "zh-Hant" => "zh-TW",
        "pt-BR" => "pt",
        var c => c,
    };

    private static string WikiLang() => L.Current switch
    {
        "zh-Hans" or "zh-Hant" => "zh",
        "pt-BR" => "pt",
        var c => c,
    };

    /// <summary>全角の英数字・記号・空白を半角にする（日本語入力がオンのまま打った「１２８０＊１．１」「ｇ　東京」など）。</summary>
    private static string Normalize(string s) => s.Normalize(NormalizationForm.FormKC);

    // ---------------------------------------------------------------------
    // 計算
    // ---------------------------------------------------------------------

    /// <summary>
    /// 入力が数式なら答え（表示用・コピー用）。数字と記号（+ - * / ^ % と括弧）だけで、記号を1つ以上含むもの。
    /// 先頭の = はあってもなくてもよい。× ÷ も使える。% は「8%」＝0.08（百分率）。
    /// </summary>
    public static (string Display, string Copy)? Calculate(string input)
    {
        var s = Normalize(input).Trim();
        if (s.StartsWith('=')) s = s[1..].Trim();
        s = s.Replace('×', '*').Replace('÷', '/').Replace('−', '-').Replace('ー', '-').Replace('－', '-')
             .Replace(",", "").Replace(" ", "");
        if (s.Length == 0 || !s.Any(char.IsDigit)) return null;
        if (s.Any(c => !(char.IsAsciiDigit(c) || "+-*/^%().".Contains(c)))) return null;
        // 数字だけ（「2024」など）は計算ではない
        if (!s.Any(c => "+-*/^%".Contains(c))) return null;
        try
        {
            var parser = new Parser(s);
            decimal value = parser.ParseExpression();
            if (!parser.AtEnd) return null;
            value = Math.Round(value, 10);
            var copy = value.ToString("0.##########", CultureInfo.InvariantCulture);
            var display = value.ToString("#,0.##########", CultureInfo.InvariantCulture);
            return (display, copy);
        }
        catch (Exception ex) when (ex is FormatException or OverflowException or DivideByZeroException)
        {
            return null;
        }
    }

    /// <summary>四則演算・べき乗・括弧・百分率の構文解析（再帰下降）。</summary>
    private sealed class Parser
    {
        private readonly string _s;
        private int _i;
        public Parser(string s) => _s = s;
        public bool AtEnd => _i >= _s.Length;
        private char Peek => _i < _s.Length ? _s[_i] : '\0';

        // 式 = 項 { (+|-) 項 }
        public decimal ParseExpression()
        {
            decimal v = ParseTerm();
            while (Peek is '+' or '-')
            {
                char op = _s[_i++];
                decimal r = ParseTerm();
                v = op == '+' ? v + r : v - r;
            }
            return v;
        }

        // 項 = 因子 { (*|/) 因子 }
        private decimal ParseTerm()
        {
            decimal v = ParseFactor();
            while (Peek is '*' or '/')
            {
                char op = _s[_i++];
                decimal r = ParseFactor();
                v = op == '*' ? v * r : v / r;
            }
            return v;
        }

        // 因子 = 単項 [ ^ 因子 ]（右結合）
        private decimal ParseFactor()
        {
            decimal b = ParseUnary();
            if (Peek != '^') return b;
            _i++;
            decimal e = ParseFactor();
            if (e == Math.Truncate(e) && Math.Abs(e) <= 64)
            {
                decimal r = 1;
                for (int k = 0; k < Math.Abs(e); k++) r *= b;
                return e < 0 ? 1 / r : r;
            }
            return (decimal)Math.Pow((double)b, (double)e);
        }

        // 単項 = [+|-] 値 [%]
        private decimal ParseUnary()
        {
            if (Peek == '-') { _i++; return -ParseUnary(); }
            if (Peek == '+') { _i++; return ParseUnary(); }
            decimal v = ParsePrimary();
            while (Peek == '%') { _i++; v /= 100; }
            return v;
        }

        private decimal ParsePrimary()
        {
            if (Peek == '(')
            {
                _i++;
                decimal v = ParseExpression();
                if (Peek != ')') throw new FormatException();
                _i++;
                return v;
            }
            int start = _i;
            while (char.IsAsciiDigit(Peek) || Peek == '.') _i++;
            if (start == _i) throw new FormatException();
            return decimal.Parse(_s[start.._i], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        }
    }
}
