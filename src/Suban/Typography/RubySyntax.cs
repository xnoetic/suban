using System.Text;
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
            if (!Reads(word, reading)) continue;
            // 「主格（が）」「起点（から）」是在举助词的例；「木（き）」「空（から）」才是读音，单独一个汉字。
            var particle = reading.Length == 1 || Particles.Contains(reading);
            return particle && (word.Length > 1 || s > 0 && ForeignText.IsHan(text[s - 1])) ? -1 : s;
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

    private static readonly HashSet<string> Particles =
        ["から", "まで", "より", "だけ", "など", "ので", "のに", "ても", "でも", "では", "には", "とは", "ほど", "くらい", "しか", "ながら"];

    private static char Hiragana(char ch) => ch is >= '\u30A1' and <= '\u30F6' ? (char)(ch - 0x60) : ch;

    /// <summary>
    /// 拼音：有几个音节就注括号前几个汉字，「费祎（yī）」只注「祎」。每个音节都要是汉语里有的，
    /// 第一个音节要带声调，「咖啡馆（café）」「简历（résumé）」这样的外文释义才不会排到字上。
    /// </summary>
    private static int PinyinBase(string text, int floor, int open, string reading)
    {
        var syllables = 0;
        foreach (var run in VowelRun().EnumerateMatches(reading))
        {
            var marked = 0;
            foreach (var ch in reading.AsSpan(run.Index, run.Length))
                if (ToneVowels.Contains(ch)) marked++;
            if (syllables == 0 && marked == 0) return -1;
            syllables += Math.Max(1, marked);
        }
        if (syllables is 0 or > MaxBase || open - floor < syllables || !IsPinyin(reading, syllables)) return -1;
        var start = open;
        for (var i = 0; i < syllables; i++)
        {
            // 扩展区的生僻字在内存里占两个 char，最需要注音的恰是这些字。
            if (start - 2 >= floor && Rune.TryCreate(text[start - 2], text[start - 1], out var r) && ForeignText.IsSupplementaryHan(r)) start -= 2;
            else if (start > floor && ForeignText.IsHan(text[start - 1])) start--;
            else return -1;
        }
        return start;
    }

    private const string LowerToneVowels = "āáǎăàōóǒŏòēéěĕèīíǐĭìūúǔŭùǖǘǚǜ";
    private const string UpperToneVowels = "ĀÁǍĂÀŌÓǑŎÒĒÉĚĔÈĪÍǏĬÌŪÚǓŬÙǕǗǙǛ";
    private const string ToneVowels = LowerToneVowels + UpperToneVowels;

    /// <summary>读音能不能恰好拆成这么多个汉语音节。</summary>
    private static bool IsPinyin(ReadOnlySpan<char> reading, int syllables)
    {
        if (syllables == 0) return reading.IsEmpty;
        Span<char> plain = stackalloc char[Math.Min(6, reading.Length)];
        for (var i = 0; i < plain.Length; i++)
        {
            var tone = ToneVowels.IndexOf(reading[i]);
            plain[i] = tone >= 0 ? "aoeiuü"[(tone % LowerToneVowels.Length) / 5] : reading[i] switch
            {
                'ɑ' => 'a',
                'ɡ' => 'g',
                'Ü' => 'ü',
                >= 'A' and <= 'Z' => (char)(reading[i] + ('a' - 'A')),
                var ch => ch,
            };
        }
        var known = Syllables.GetAlternateLookup<ReadOnlySpan<char>>();
        for (var length = plain.Length; length > 0; length--)
        {
            // 「么」只有轻声，带调的 mé 是外文；全大写缩写（如 ÀBC）也不是拼音。
            if (!known.Contains(plain[..length])
                || (plain[..length] is "me" && ToneVowels.Contains(reading[1]))
                || HasMidSyllableUppercase(reading[..length])) continue;
            var rest = reading[length..];
            if (!rest.IsEmpty && rest[0] is ' ' or '\'' or '’' or '-') rest = rest[1..];
            if (IsPinyin(rest, syllables - 1)) return true;
        }
        return false;
    }

    private static bool HasMidSyllableUppercase(ReadOnlySpan<char> syllable)
    {
        for (var i = 1; i < syllable.Length; i++)
            if (syllable[i] is >= 'A' and <= 'Z' or 'Ü' || UpperToneVowels.Contains(syllable[i]))
                return true;
        return false;
    }

    // 声母后面列出能与它相拼的韵母；零声母写作「-」。
    private static readonly HashSet<string> Syllables = [.. """
        - a ai an ang ao e ei en eng er o ou
        b a ai an ang ao ei en eng i ian iao ie in ing o u
        p a ai an ang ao ei en eng i ian iao ie in ing o ou u
        m a ai an ang ao e ei en eng i ian iao ie in ing iu o ou u
        f a an ang ei en eng o ou u
        d a ai an ang ao e ei en eng i ia ian iao ie ing iu ong ou u uan ui un uo
        t a ai an ang ao e eng i ian iao ie ing ong ou u uan ui un uo
        n a ai an ang ao e ei en eng i ian iang iao ie in ing iu ong ou u uan un uo ü üe
        l a ai an ang ao e ei eng i ia ian iang iao ie in ing iu o ong ou u uan un uo ü üe
        g a ai an ang ao e ei en eng ong ou u ua uai uan uang ui un uo
        k a ai an ang ao e ei en eng ong ou u ua uai uan uang ui un uo
        h a ai an ang ao e ei en eng ong ou u ua uai uan uang ui un uo
        j i ia ian iang iao ie in ing iong iu u uan ue un
        q i ia ian iang iao ie in ing iong iu u uan ue un
        x i ia ian iang iao ie in ing iong iu u uan ue un
        zh a ai an ang ao e ei en eng i ong ou u ua uai uan uang ui un uo
        ch a ai an ang ao e en eng i ong ou u ua uai uan uang ui un uo
        sh a ai an ang ao e ei en eng i ou u ua uai uan uang ui un uo
        r an ang ao e en eng i ong ou u ua uan ui un uo
        z a ai an ang ao e ei en eng i ong ou u uan ui un uo
        c a ai an ang ao e en eng i ong ou u uan ui un uo
        s a ai an ang ao e en eng i ong ou u uan ui un uo
        y a an ang ao e i in ing o ong ou u uan ue un
        w a ai an ang ei en eng o u
        """.Split('\n').Select(line => line.Trim().Split(' ')).SelectMany(p => p[1..].Select(final => p[0] == "-" ? final : p[0] + final))];

    // 每次重复只吃一个字母：写成「字母串(分隔?字母串)*」遇上括号里的长英文会指数回溯。
    [GeneratedRegex(@"（([\u3041-\u309F\u30A1-\u30FA\u30FC]+|[A-Za-zɑɡüÜ" + ToneVowels + @"](?:[ '’\-]?[A-Za-zɑɡüÜ" + ToneVowels + @"])*)）")]
    private static partial Regex Reading();

    [GeneratedRegex("[AEIOUaeiouɑüÜ" + ToneVowels + "]+")]
    private static partial Regex VowelRun();
}
