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

    public string Convert(string text, string lang)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var table = lang == Script.Hans ? _toHans : _toHant;
        if (!ContainsKana(text)) return table.Apply(text);
        if (!text.Contains('\n')) return text;
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
            if (!ContainsKana(lines[i])) lines[i] = table.Apply(lines[i]);
        return string.Join('\n', lines);
    }

    // 间隔号「・」（U+30FB）也编在片假名区里，中文的篇名、回目、人名常用，不算假名。
    private static bool ContainsKana(string s)
    {
        foreach (var ch in s)
            if (ch is >= '\u3040' and <= '\u30FF' and not '\u30FB' or >= '\u31F0' and <= '\u31FF')
                return true;
        return false;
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
            var result = new StringBuilder(text.Length);
            for (var i = 0; i < text.Length;)
            {
                var word = _words.TryGetValue(text[i], out var words)
                    ? words.Find(w => string.CompareOrdinal(text, i, w.From, 0, w.From.Length) == 0)
                    : default;
                result.Append(word.To ?? _chars.GetValueOrDefault(text[i], text[i]).ToString());
                i += word.From?.Length ?? 1;
            }
            return result.ToString();
        }
    }
}
