using System.Text;

namespace Suban;

/// <summary>
/// 外文判定：假名、西文与西里尔字母的占比、日文字集之外的汉字。供简繁保护、现代段落分类与注音识别共用。
/// </summary>
public static class ForeignText
{
    // 间隔号「・」（U+30FB）也编在片假名区里，中文的篇名、回目、人名常用，不算假名。
    public static bool IsKana(char ch) =>
        ch is >= '\u3041' and <= '\u309F' or >= '\u30A1' and <= '\u30FF' and not '\u30FB'
            or >= '\u31F0' and <= '\u31FF' or >= '\uFF66' and <= '\uFF9F';

    public static bool IsHan(char ch) => ch is >= '\u3400' and <= '\u9FFF' or '\u3005' or '\u3007' or >= '\uF900' and <= '\uFAFF';

    public static bool IsSupplementaryHan(Rune r) => r.Value is >= 0x20000 and <= 0x3347F;

    public static bool IsLatin(char ch) =>
        ch is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '\u00C0' and <= '\u02AF' and not ('\u00D7' or '\u00F7');

    public static bool IsCyrillic(char ch) => ch is >= '\u0400' and <= '\u052F';

    public static bool HasKana(ReadOnlySpan<char> text)
    {
        foreach (var ch in text)
            if (IsKana(ch)) return true;
        return false;
    }

    /// <summary>
    /// 这段文字里有没有日文书写不会用到的汉字（如「这」「说」「词」）。有，就一定是中文；
    /// 没有，则可能是「写真」「学会」这样两种语言同形的词，拿不准。
    /// </summary>
    public static bool HasChineseOnlyHan(ReadOnlySpan<char> text)
    {
        foreach (var ch in text)
            if (ch is >= '\u3400' and <= '\u9FFF' && !JapaneseHan.Value[ch - '\u3400']) return true;
        return false;
    }

    /// <summary>以西文、西里尔字母或日文为主的段落。</summary>
    public static bool IsDominant(string text)
    {
        if (text.Contains("$$", StringComparison.Ordinal)) return false;
        var (latin, cyrillic, kana, han) = Tally(text);
        var foreign = latin + cyrillic + kana;
        if (foreign < 4) return false;
        if (foreign > han) return true;
        // 日语正式文体汉字常多于假名。整段没有中文独有的字，假名又不只是夹在里面的一两个词，仍按日文排。
        return kana >= 4 && kana * 3 >= han && !HasChineseOnlyHan(text);
    }

    /// <summary>
    /// 段落的语言标记，供浏览器断词、选字形和读屏软件换语音。夹着汉字的英文、俄文教学句不标，
    /// 免得把里头的中文也读成外文。
    /// </summary>
    public static string? LangOf(string text)
    {
        var (latin, cyrillic, kana, han) = Tally(text);
        if (kana > 0) return kana >= latin && !HasChineseOnlyHan(text) ? "ja" : null;
        if (han > 0) return null;
        if (cyrillic > latin) return "ru";
        // 带附加符号的拉丁字母可能是法、德、西文，也可能是音标，认不准就不标。
        return latin > 0 && cyrillic == 0 && !text.AsSpan().ContainsAnyInRange('\u00C0', '\u024F') ? "en" : null;
    }

    private static (int Latin, int Cyrillic, int Kana, int Han) Tally(string text)
    {
        int latin = 0, cyrillic = 0, kana = 0, han = 0;
        foreach (var ch in text)
        {
            if (IsLatin(ch)) latin++;
            else if (IsHan(ch)) han++;
            else if (IsKana(ch)) kana++;
            else if (IsCyrillic(ch)) cyrillic++;
        }
        return (latin, cyrillic, kana, han);
    }

    // 日文字集以 Windows-31J（代码页 932）为准：JIS 第一、第二水准的汉字都在里面，中文简化字除了
    // 与日文新字体同形的（国、学、写、会……）都不在。只建表一次，不改动进程的编码注册。
    private static readonly Lazy<bool[]> JapaneseHan = new(() =>
    {
        var encoding = CodePagesEncodingProvider.Instance.GetEncoding(
            932, new EncoderReplacementFallback(""), DecoderFallback.ReplacementFallback)!;
        var known = new bool['\u9FFF' - '\u3400' + 1];
        Span<char> one = stackalloc char[1];
        for (var i = 0; i < known.Length; i++)
        {
            one[0] = (char)('\u3400' + i);
            known[i] = encoding.GetByteCount(one) == 2;
        }
        return known;
    });
}
