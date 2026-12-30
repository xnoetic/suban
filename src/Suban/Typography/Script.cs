using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace Suban;

/// <summary>
/// 简体和繁体常量与浏览器字体选择。具体换字表由 <see cref="ScriptTables"/> 从 Supabase 或本机目录载入。
/// </summary>
public static partial class Script
{
    public const string Hans = "zh-Hans";
    public const string Hant = "zh-Hant";

    /// <summary>读者选的字体。没选过就看浏览器的语言：台湾、香港、澳门用繁体，其余用简体。</summary>
    public static string Of(HttpRequest request) => request.Cookies["script"] switch
    {
        "hans" => Hans,
        "hant" => Hant,
        _ => request.GetTypedHeaders().AcceptLanguage
            .OrderByDescending(l => l.Quality ?? 1)
            .Select(l => l.Value.ToString())
            .FirstOrDefault(l => l.StartsWith("zh", StringComparison.OrdinalIgnoreCase)) is { } zh && Traditional().IsMatch(zh) ? Hant : Hans,
    };

    [GeneratedRegex("hant|tw|hk|mo", RegexOptions.IgnoreCase)]
    private static partial Regex Traditional();
}

/// <summary>
/// 简繁对照表实例。底本用哪种就存哪种，另一种按表换出来，只换字形、不改字数。
/// 每次从 Supabase 刷新书目时一并重建，加新词条不用重启或重打镜像。
/// </summary>
public sealed partial class ScriptTables
{
    private readonly Table _toHans;
    private readonly Table _toHant;

    private ScriptTables(Table toHans, Table toHant) => (_toHans, _toHant) = (toHans, toHant);

    private static readonly Lazy<ScriptTables> DefaultTables = new(LoadEmbeddedDefault);

    public static ScriptTables Empty { get; } = Load("", "");

    /// <summary>载入素版内嵌的通用简繁对照基础词表，不依赖磁盘路径。</summary>
    public static ScriptTables LoadDefault() => DefaultTables.Value;

    private static ScriptTables LoadEmbeddedDefault()
    {
        var asm = typeof(ScriptTables).Assembly;
        static string Read(Assembly a, string name)
        {
            using var stream = a.GetManifestResourceStream(name)
                ?? throw new InvalidDataException($"素版程序集缺少内嵌简繁词表：{name}");
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return reader.ReadToEnd();
        }
        return Load(Read(asm, "Suban.Glyphs.hant-hans.txt"), Read(asm, "Suban.Glyphs.hans-hant.txt"));
    }

    public static ScriptTables Load(string toHansText, string toHantText) =>
        new(Table.Parse(toHansText), Table.Parse(toHantText));

    public static ScriptTables FromDirectory(string dir) =>
        Load(File.ReadAllText(Path.Combine(dir, "hant-hans.txt")), File.ReadAllText(Path.Combine(dir, "hans-hant.txt")));

    /// <summary>
    /// 换成简体或繁体。夹着日文的一行不整行换：带假名的分句原样留着，其余分句里有中文独有的字才换，
    /// 所以「写真」不会变成「寫真」，同一行里的中文讲解照常变繁体。
    /// </summary>
    public string Convert(string text, string lang) => Convert(text, lang, mixed: false);

    /// <summary><paramref name="mixed"/> 表示上下文里有日文（同一行表格、外语教材）：没有假名也不能断定是中文。</summary>
    internal string Convert(string text, string lang, bool mixed)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var table = lang == Script.Hans ? _toHans : _toHant;
        if (!mixed && !ForeignText.HasKana(text)) return table.Apply(text);

        var result = new StringBuilder(text.Length);
        for (var at = 0; at < text.Length;)
        {
            var end = text.IndexOf('\n', at);
            end = end < 0 ? text.Length : end + 1;
            var line = text.AsSpan(at, end - at);
            if (mixed || ForeignText.HasKana(line)) AppendMixed(result, line, table);
            else table.Append(result, line);
            at = end;
        }
        return result.ToString();
    }

    private static readonly System.Buffers.SearchValues<char> SentenceEnds = System.Buffers.SearchValues.Create("。！？；\n");
    // 左括号不分句：「这张写真（しゃしん）」的读音跟着前面的词走，拆开就看不出那是日文了。
    private static readonly System.Buffers.SearchValues<char> ClauseEnds = System.Buffers.SearchValues.Create("，、：:「」『』“”‘’）)/|　\t。！？；\n");

    private static void AppendMixed(StringBuilder result, ReadOnlySpan<char> line, Table table)
    {
        while (!line.IsEmpty)
        {
            var sentence = Take(ref line, SentenceEnds);
            if (!ForeignText.HasKana(sentence))
            {
                AppendIfChinese(result, sentence, table);
                continue;
            }
            while (!sentence.IsEmpty)
            {
                var clause = Take(ref sentence, ClauseEnds);
                if (ForeignText.HasKana(clause)) result.Append(clause);
                else AppendIfChinese(result, clause, table);
            }
        }
    }

    private static void AppendIfChinese(StringBuilder result, ReadOnlySpan<char> part, Table table)
    {
        if (ForeignText.HasChineseOnlyHan(part)) table.Append(result, part);
        else result.Append(part);
    }

    private static ReadOnlySpan<char> Take(ref ReadOnlySpan<char> rest, System.Buffers.SearchValues<char> ends)
    {
        var cut = rest.IndexOfAny(ends) + 1;
        var part = cut == 0 ? rest : rest[..cut];
        rest = rest[part.Length..];
        return part;
    }

    /// <summary>生成简繁互通的检索文本：保留原词并附加另一字体（仅字形不同时），便于按简繁任意输入匹配。</summary>
    public string SearchText(Book book, params string?[] extra) =>
        SearchText([book.Title, book.By, book.Id, .. book.Aliases, .. extra]);

    /// <summary>生成简繁互通的检索文本：保留原词并附加另一字体（仅字形不同时），便于按简繁任意输入匹配。</summary>
    public string SearchText(params string?[] parts)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var sb = new StringBuilder();
        void Add(string s)
        {
            if (s.Length == 0 || !seen.Add(s)) return;
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(s);
        }
        foreach (var raw in parts)
        {
            var text = raw?.Trim();
            if (string.IsNullOrEmpty(text)) continue;
            Add(text);
            Add(Convert(text, Script.Hans));
            Add(Convert(text, Script.Hant));
        }
        return sb.ToString();
    }

    /// <summary>异文讲的就是用字不同。换过以后两边变得一样的，那一条保留原来的字。</summary>
    public string ConvertVariants(string text, string lang)
    {
        var done = new StringBuilder();
        var at = 0;
        foreach (Match m in Pair().Matches(text))
        {
            if (Convert(m.Groups[1].Value, lang) != Convert(m.Groups[2].Value, lang)) continue;
            done.Append(Convert(text[at..m.Index], lang)).Append(m.Value);
            at = m.Index + m.Length;
        }
        return done.Append(Convert(text[at..], lang)).ToString();
    }

    [GeneratedRegex("「([^」]+)」作「([^」]+)」")]
    private static partial Regex Pair();

    /// <summary>对照表：先找词，长的优先；没有词再逐字换。</summary>
    private sealed class Table
    {
        private readonly Dictionary<char, char> _chars = [];
        private readonly Dictionary<char, List<(string From, string To)>> _words = [];

        public static Table Parse(string content)
        {
            var table = new Table();
            foreach (var raw in content.ReplaceLineEndings("\n").Split('\n'))
            {
                if (raw.Length == 0 || raw[0] == '#') continue;
                if (raw.Split('→') is [var from, var to])
                {
                    table.Add(from, to);
                    continue;
                }
                foreach (var pair in raw.Split(' '))
                    if (pair.Length >= 2) table.Add(pair[..^1], pair[^1..]);
            }
            foreach (var words in table._words.Values)
                words.Sort((a, b) => b.From.Length.CompareTo(a.From.Length));
            return table;
        }

        /// <summary>生僻字在内存里占两个 char，也按词存。</summary>
        private void Add(string from, string to)
        {
            if (from.EnumerateRunes().Count() != to.EnumerateRunes().Count())
                throw new InvalidDataException($"对照表里「{from}」和「{to}」字数不同。");
            if (from.Length == 1)
                _chars[from[0]] = to[0];
            else if (_words.TryGetValue(from[0], out var list))
                list.Add((from, to));
            else
                _words[from[0]] = [(from, to)];
        }

        public string Apply(string text)
        {
            // 大半标点、数字和已是目标字形的短句一个字也不用换，直接还回原串。
            var first = 0;
            while (first < text.Length && !_chars.ContainsKey(text[first]) && !_words.ContainsKey(text[first])) first++;
            if (first == text.Length) return text;
            var result = new StringBuilder(text.Length).Append(text, 0, first);
            Append(result, text.AsSpan(first));
            return result.ToString();
        }

        public void Append(StringBuilder result, ReadOnlySpan<char> text)
        {
            for (var i = 0; i < text.Length;)
            {
                if (_words.TryGetValue(text[i], out var words) && Match(words, text[i..]) is { } word)
                {
                    result.Append(word.To);
                    i += word.From.Length;
                    continue;
                }
                result.Append(_chars.GetValueOrDefault(text[i], text[i]));
                i++;
            }
        }

        private static (string From, string To)? Match(List<(string From, string To)> words, ReadOnlySpan<char> text)
        {
            foreach (var word in words)
                if (text.StartsWith(word.From, StringComparison.Ordinal)) return word;
            return null;
        }
    }
}
