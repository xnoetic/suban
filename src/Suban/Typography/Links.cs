namespace Suban;

/// <summary>
/// 源流上的一条线：<see cref="From"/> 的原文里提到了 <see cref="To"/>。<see cref="Word"/> 是主检索词，
/// <see cref="AllWords"/> 是本条连线在来源书中实际生效的全部检索词（主词、连线补充词与目标书命中别名合并去重），
/// <see cref="Count"/> 是去重后找到几处，载入时现数。同一篇原文的两种本子之间也连一条，没有 Word。
/// </summary>
public sealed record Link(
    string From,
    string To,
    string Word,
    string Says,
    int Count,
    IReadOnlyList<string>? Words = null)
{
    public IReadOnlyList<string> AllWords => Words is { Count: > 0 } ? Words
        : string.IsNullOrEmpty(Word) ? [] : [Word];
}

/// <summary>源流连线定义，存在 Supabase 的 dengxia_links 表（底稿在 classics/catalog.json）。</summary>
public sealed record LinkDef(
    string Kind,
    string From,
    string To,
    string Word,
    string Says,
    IReadOnlyList<string>? Words = null);

public static class Links
{
    public const string Quoted = "quoted";
    public const string SameText = "same_text";

    public static IReadOnlyList<Link> Load(
        IReadOnlyList<LinkDef> defs,
        Finder finder,
        IReadOnlySet<string> allBooks,
        IReadOnlySet<string> activeBooks,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? aliasesByBook = null)
    {
        var result = new List<Link>(defs.Count);
        foreach (var d in defs)
        {
            if (!allBooks.Contains(d.From))
                throw new InvalidDataException($"源流连线的来源书「{d.From}」不在书目里。");
            if (!allBooks.Contains(d.To))
                throw new InvalidDataException($"源流连线的目标书「{d.To}」不在书目里。");
            if (!activeBooks.Contains(d.From) || !activeBooks.Contains(d.To))
                continue;
            if (d.Kind == SameText)
            {
                result.Add(new Link(d.From, d.To, "", d.Says, 0));
                continue;
            }
            if (d.Kind != Quoted)
                throw new InvalidDataException($"源流连线类型「{d.Kind}」不支持，只能是 {Quoted} 或 {SameText}。");

            if (!finder.ContainsInBook(d.Word, d.From))
                throw new InvalidDataException($"{d.From} 里没有「{d.Word}」，源流上这条线没有依据。");

            var effective = new List<string>();
            var seenNorm = new HashSet<string>(StringComparer.Ordinal);
            void AddTerm(string term)
            {
                var trimmed = term.Trim();
                if (trimmed.Length == 0) return;
                var norm = finder.NormalizeQuery(trimmed);
                if (norm.Length == 0 || !seenNorm.Add(norm)) return;
                effective.Add(trimmed);
            }

            AddTerm(d.Word);

            if (d.Words is { Count: > 0 })
            {
                foreach (var raw in d.Words)
                {
                    var extra = raw.Trim();
                    if (extra.Length == 0) continue;
                    if (!finder.ContainsInBook(extra, d.From))
                        throw new InvalidDataException($"{d.From} 里没有「{extra}」，源流连线（{d.From} -> {d.To}）的补充词没有依据。");
                    AddTerm(extra);
                }
            }

            if (aliasesByBook is not null && aliasesByBook.TryGetValue(d.To, out var aliases))
            {
                foreach (var raw in aliases)
                {
                    var alias = raw.Trim();
                    if (alias.Length == 0) continue;
                    var norm = finder.NormalizeQuery(alias);
                    if (norm.Length == 0 || seenNorm.Contains(norm)) continue;
                    if (finder.ContainsInBook(alias, d.From))
                        AddTerm(alias);
                }
            }

            var count = finder.CountAnyInBook(effective, d.From);
            if (count == 0)
                throw new InvalidDataException($"{d.From} 里没有「{d.Word}」，源流上这条线没有依据。");
            result.Add(new Link(d.From, d.To, d.Word, d.Says, count, effective));
        }
        return result;
    }
}
