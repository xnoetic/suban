using System.Text;

namespace Suban;

/// <summary>
/// 从所有的书里找一句话。只比字，不管标点和空白：四库本没有标点，读者也未必记得在哪里断句。
/// 位置和 <see cref="Block.At"/> 一样，是这一卷第几个字。
/// </summary>
public sealed class Finder
{
    private const int MaxWords = 80;
    private const int PerBook = 3;
    private const int InOneBook = 40;

    public sealed record Hit(string Book, string Name, string Volume, string Title, string Url, int[] Part, string Text, int[] Word);
    public sealed record InBook(string Id, string Name, int Count, IReadOnlyList<Hit> Hits);

    public sealed record Page(Book Book, Volume Volume, Rune[] Runes, string Letters, int[] At);

    // 只常驻检索需要的字串。码点、偏移表仅在命中或展开该卷批校时构造。
    private sealed record Entry(Book Book, Volume Volume, Lazy<string> Letters);
    private readonly ScriptTables _scripts;
    private readonly IReadOnlyList<IReadOnlyList<Entry>> _books;
    private readonly IReadOnlyDictionary<string, IReadOnlyList<Entry>> _byBook;
    private readonly Func<string, bool> _sees = _ => true;

    /// <summary>
    /// 给了上一份，没重读的书就接着用它算好的字串；简繁表变了的，只有出现改动过的词的那几卷要重算。
    /// 还没算过的另起一个：算到一半内存不够的，会一直记着那次的错，不能带过来。
    /// </summary>
    public Finder(Library library, ScriptTables scripts, Finder? before = null)
    {
        _scripts = scripts;
        var words = before is null || before._scripts == scripts ? null : scripts.Unlike(before._scripts);
        _books = [.. library.Books.Where(book => book.Volumes.Count > 0).Select(IReadOnlyList<Entry> (book) =>
        {
            if (before is null || !before._byBook.TryGetValue(book.Id, out var had) || !ReferenceEquals(had[0].Book, book))
                return [.. book.Volumes.Select(volume => Unread(book, volume, scripts))];
            return [.. had.Select(e => e.Letters.IsValueCreated && (words is null || !e.Volume.Plain.AsSpan().ContainsAny(words))
                ? e : Unread(book, e.Volume, scripts))];
        })];
        _byBook = _books.ToDictionary(g => g[0].Book.Id, StringComparer.Ordinal);
    }

    // 单独写成一个方法：字串用到时才算，在那以前它记着这里的全部变量。写在上面会把上一份也记住，历次换下来的旧书目就都收不回来了。
    private static Entry Unread(Book book, Volume volume, ScriptTables scripts) =>
        new(book, volume, new(() => LettersOf(volume.Plain, scripts, null, book.UsesRuby)));

    private Finder(Finder all, Func<string, bool> sees) => (_scripts, _books, _byBook, _sees) = (all._scripts, all._books, all._byBook, sees);

    /// <summary>检索字串已经算好的有几卷。供宿主核对热刷新以后接着用了多少。</summary>
    public int Ready => _books.Sum(book => book.Count(e => e.Letters.IsValueCreated));

    /// <summary>共享索引，计数前跳过读者看不见的书。</summary>
    public Finder Only(Func<string, bool> sees) => new(this, id => _sees(id) && sees(id));

    public Page ForVolume(Book book, Volume volume) => Read(book, volume, _scripts);

    private static Page Read(Book book, Volume volume, ScriptTables scripts)
    {
        var original = volume.Plain;
        var at = new List<int>(original.Length);
        var letters = LettersOf(original, scripts, at, book.UsesRuby);
        return new(book, volume, [.. original.EnumerateRunes()], letters, [.. at]);
    }

    // 全库检索时不为每卷临时生成三套数组。只在需要定位原字时记录简体字串的 UTF-16 偏移。
    // 开启括号注音时略过 [Open..End) 里的拼音/假名，避免词中注音切断原词检索、互引与校记定位，原文字位偏移丝毫不变。
    private static string LettersOf(string original, ScriptTables scripts, List<int>? at, bool skipRuby)
    {
        var rubies = skipRuby && original.Contains('（') ? RubySyntax.FindSpans(original) : [];
        var plain = scripts.Convert(original, Script.Hans).EnumerateRunes();
        var letters = new StringBuilder(original.Length);
        var i = -1;
        var ri = 0;
        foreach (var rune in original.EnumerateRunes())
        {
            i++;
            if (!plain.MoveNext()) throw new InvalidDataException("简繁换字丢失原文字位。");
            while (ri < rubies.Count && rubies[ri].End <= i) ri++;
            if (ri < rubies.Count && i >= rubies[ri].Open && i < rubies[ri].End) continue;
            if (!Rune.IsLetterOrDigit(rune)) continue;
            letters.Append(plain.Current);
            if (at is not null)
                for (var k = 0; k < plain.Current.Utf16SequenceLength; k++) at.Add(i);
        }
        if (plain.MoveNext()) throw new InvalidDataException("简繁换字增加原文字位。");
        return letters.ToString();
    }

    internal string NormalizeQuery(string words) =>
        string.Concat(_scripts.Convert(words, Script.Hans).EnumerateRunes().Where(Rune.IsLetterOrDigit).Take(MaxWords));

    /// <summary>
    /// 在纯字序列上用多个已规范化的检索词找出互不重叠的命中区间（长词优先，按起始位置升序）。
    /// 供跨书源流计数、/find 多词展开与正文行内互引锚点共用，保证三处计数与区间完全一致。
    /// </summary>
    internal static List<(int Start, int End)> FindNonOverlappingInLetters(string letters, IReadOnlyList<string> normalizedQueries)
    {
        if (normalizedQueries.Count == 0 || letters.Length == 0) return [];
        if (normalizedQueries.Count == 1)
        {
            var q = normalizedQueries[0];
            var single = new List<(int Start, int End)>();
            if (q.Length == 0) return single;
            for (var i = letters.IndexOf(q, StringComparison.Ordinal); i >= 0; i = letters.IndexOf(q, i + q.Length, StringComparison.Ordinal))
                single.Add((i, i + q.Length));
            return single;
        }

        var ordered = normalizedQueries
            .Where(q => q.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .OrderByDescending(q => q.Length)
            .ThenBy(q => q, StringComparer.Ordinal)
            .ToArray();
        if (ordered.Length == 0) return [];

        var accepted = new List<(int Start, int End)>();
        foreach (var q in ordered)
        {
            var posAt = 0;
            while (posAt < letters.Length)
            {
                var i = letters.IndexOf(q, posAt, StringComparison.Ordinal);
                if (i < 0) break;
                var end = i + q.Length;
                var slot = LowerBound(accepted, i);
                if (slot > 0 && accepted[slot - 1].End > i)
                {
                    posAt = accepted[slot - 1].End;
                    continue;
                }
                if (slot < accepted.Count && accepted[slot].Start < end)
                {
                    posAt = accepted[slot].End;
                    continue;
                }
                accepted.Insert(slot, (i, end));
                posAt = end;
            }
        }
        return accepted;
    }

    private static int LowerBound(List<(int Start, int End)> spans, int start)
    {
        int lo = 0, hi = spans.Count;
        while (lo < hi)
        {
            var mid = lo + ((hi - lo) >> 1);
            if (spans[mid].Start < start) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    /// <summary>读者打的是简体还是繁体都行。</summary>
    public IReadOnlyList<InBook> Find(string words, string? only)
    {
        var q = NormalizeQuery(words);
        if (q == "") return [];
        return FindNormalized([q], only);
    }

    /// <summary>检查某部书正文里是否出现过该词（只读纯字索引，不构建码点与摘句）。</summary>
    internal bool ContainsInBook(string words, string bookId)
    {
        var q = NormalizeQuery(words);
        if (q.Length == 0 || !_sees(bookId) || !_byBook.TryGetValue(bookId, out var entries)) return false;
        foreach (var entry in entries)
            if (entry.Letters.Value.Contains(q, StringComparison.Ordinal))
                return true;
        return false;
    }

    /// <summary>统计多个词在某部书里的去重总命中处数（只读纯字索引，不构建码点与摘句）。</summary>
    internal int CountAnyInBook(IReadOnlyList<string> queries, string bookId)
    {
        if (queries.Count == 0 || !_sees(bookId) || !_byBook.TryGetValue(bookId, out var entries)) return 0;
        var normalized = queries
            .Select(NormalizeQuery)
            .Where(q => q.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (normalized.Length == 0) return 0;
        var total = 0;
        foreach (var entry in entries)
            total += FindNonOverlappingInLetters(entry.Letters.Value, normalized).Count;
        return total;
    }

    /// <summary>用多个词在同一部书或全库里合并查找，长词优先去重，按原文先后返回。</summary>
    public IReadOnlyList<InBook> FindAny(IReadOnlyList<string> queries, string? only)
    {
        if (queries.Count == 0) return [];
        var normalized = queries
            .Select(NormalizeQuery)
            .Where(q => q.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (normalized.Length == 0) return [];
        return FindNormalized(normalized, only);
    }

    private IReadOnlyList<InBook> FindNormalized(string[] queries, string? only)
    {
        var limit = only is null ? PerBook : InOneBook;
        var found = new List<InBook>();
        IEnumerable<IReadOnlyList<Entry>> groups;
        if (only is not null)
            groups = _sees(only) && _byBook.TryGetValue(only, out var one) ? [one] : [];
        else
            groups = _books.Where(entries => _sees(entries[0].Book.Id));

        foreach (var entries in groups)
        {
            var book = entries[0].Book;
            var hits = new List<Hit>();
            var count = 0;
            foreach (var entry in entries)
            {
                var letters = entry.Letters.Value;
                var spans = FindNonOverlappingInLetters(letters, queries);
                if (spans.Count == 0) continue;
                Page? page = null;
                foreach (var (s, e) in spans)
                {
                    if (++count > limit) continue;
                    page ??= ForVolume(entry.Book, entry.Volume);
                    hits.Add(Show(page, page.At[s], page.At[e - 1] + 1));
                }
            }
            if (count > 0) found.Add(new(book.Id, book.Title, count, hits));
        }
        return found;
    }

    /// <summary>前后多带一点，尽量在断句的地方收住，不出这一段。</summary>
    private static Hit Show(Page page, int start, int end)
    {
        var (from, to) = (start, end);
        var runes = page.Runes;
        bool Stop(int i) => Rune.IsPunctuation(runes[i]);
        bool Edge(int i) => runes[i].Value == '\n';
        while (from > 0 && !Edge(from - 1) && start - from < 40 && (start - from < 14 || !Stop(from - 1))) from--;
        while (to < runes.Length && !Edge(to) && to - end < 70 && (to - end < 30 || !Stop(to - 1))) to++;
        while (from < start && (Stop(from) || Rune.IsWhiteSpace(runes[from]))) from++;

        var place = page.Volume.Headings.LastOrDefault(h => h.At <= start)?.Text;
        var title = place is null || place == page.Volume.Title ? page.Volume.Title : page.Book.Volumes.Count == 1 ? place : $"{page.Volume.Title}　{place}";
        return new(page.Book.Id, page.Book.Title, page.Volume.Slug, title,
            $"{page.Book.Url}/full/{page.Volume.Slug}#w{from}-{to}", [from, to],
            string.Concat(runes[from..to]), [start - from, end - from]);
    }
}
