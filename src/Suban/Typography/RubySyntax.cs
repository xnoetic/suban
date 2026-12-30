using System.Text.RegularExpressions;

namespace Suban;

/// <summary>
/// 一处注音：<c>写真（しゃしん）</c> 或 <c>踌躇（chóuchú）</c>。区间按 Rune 计，
/// 被注的字是 [Start, Open)，左括号占 Open 一字，右括号占 End - 1 一字。
/// </summary>
public readonly record struct RubySpan(int Start, int Open, int End);

/// <summary>
/// 括号注音识别。底本照常写成「汉字（读音）」，括号和读音都是原文、照样计字；
/// 页面用 &lt;ruby&gt; 把读音排到字上，括号落在 &lt;rp&gt; 里，剥去标签后与原文逐字相同。
/// 拿不准读音对应哪几个字时不排，保留括号原样。
/// </summary>
public static partial class RubySyntax
{
    private const int MaxBase = 12;

    public static IReadOnlyList<RubySpan> FindSpans(string text)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains('（')) return [];
        List<RubySpan>? spans = null;
        var floor = 0;
        foreach (Match m in Reading().Matches(text))
        {
            var open = m.Index;
            var reading = m.Groups[1].Value;
            var start = ForeignText.IsKana(reading[0])
                ? KanaBase(text, floor, open, reading)
                : PinyinBase(text, floor, open, reading);
            if (start < 0) continue;
            floor = open + m.Length;
            (spans ??= []).Add(new(Runes(text, start), Runes(text, open), Runes(text, floor)));
        }
        return spans ?? (IReadOnlyList<RubySpan>)[];
    }

    private static int Runes(string text, int end)
    {
        var count = 0;
        for (var i = 0; i < end; i++)
            if (!char.IsLowSurrogate(text[i])) count++;
        return count;
    }

    /// <summary>
    /// 振假名：从括号往左取汉字（可夹送假名），取读音对得上的最长一段。
    /// 「食べ物（たべもの）」整词带注，「の写真（しゃしん）」里的助词留在外面。
    /// </summary>
    private static int KanaBase(string text, int floor, int open, string reading)
    {
        var left = open;
        while (left > floor && open - left < MaxBase && (ForeignText.IsHan(text[left - 1]) || ForeignText.IsKana(text[left - 1]))) left--;
        for (var s = left; s < open; s++)
        {
            var word = text.AsSpan(s, open - s);
            if (ForeignText.HasChineseOnlyHan(word)) continue;
            if (Reads(word, reading)) return s;
        }
        return -1;
    }

    /// <summary>假名逐字对上读音，每个汉字读一到五个假名。「助詞（は）」字数比读音还多，对不上。</summary>
    private static bool Reads(ReadOnlySpan<char> word, ReadOnlySpan<char> reading)
    {
        if (word.IsEmpty) return reading.IsEmpty;
        if (ForeignText.IsKana(word[0]))
            return !reading.IsEmpty && Hiragana(word[0]) == Hiragana(reading[0]) && Reads(word[1..], reading[1..]);

        var run = 0;
        while (run < word.Length && ForeignText.IsHan(word[run])) run++;
        // 「名詞（めいし）」是读音，「助詞（から）」是举例。
        if (word[run - 1] == '詞' && run == word.Length && !reading.EndsWith("し")) return false;
        for (var take = run; take <= Math.Min(reading.Length, run * 5); take++)
            if (Reads(word[run..], reading[take..])) return true;
        return false;
    }

    private static char Hiragana(char ch) => ch is >= '\u30A1' and <= '\u30F6' ? (char)(ch - 0x60) : ch;

    /// <summary>拼音：有几个音节就注括号前几个汉字，「费祎（yī）」只注「祎」。至少要有一个声调，免得把英文释义当成拼音。</summary>
    private static int PinyinBase(string text, int floor, int open, string reading)
    {
        var syllables = 0;
        var tones = 0;
        foreach (var run in VowelRun().EnumerateMatches(reading))
        {
            var marked = 0;
            foreach (var ch in reading.AsSpan(run.Index, run.Length))
                if (ToneVowels.Contains(ch)) marked++;
            tones += marked;
            syllables += Math.Max(1, marked);
        }
        if (tones == 0 || open - floor < syllables) return -1;
        var start = open;
        for (var i = 0; i < syllables; i++)
        {
            // 扩展区的生僻字在内存里占两个 char，最需要注音的恰是这些字。
            if (start - 2 >= floor && char.IsSurrogatePair(text[start - 2], text[start - 1])) start -= 2;
            else if (start > floor && ForeignText.IsHan(text[start - 1])) start--;
            else return -1;
        }
        return start;
    }

    private const string ToneVowels = "āáǎăàōóǒŏòēéěĕèīíǐĭìūúǔŭùǖǘǚǜ";

    // 每次重复只吃一个字母：写成「字母串(分隔?字母串)*」遇上括号里的长英文会指数回溯。
    [GeneratedRegex(@"（([\u3041-\u309F\u30A1-\u30FA\u30FC]+|[a-zɑɡü" + ToneVowels + @"](?:[ '’\-]?[a-zɑɡü" + ToneVowels + @"])*)）")]
    private static partial Regex Reading();

    [GeneratedRegex("[aeiouɑü" + ToneVowels + "]+")]
    private static partial Regex VowelRun();
}
