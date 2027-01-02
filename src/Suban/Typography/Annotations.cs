using System.IO.Compression;
#if !SUBAN_CORE
using Microsoft.Extensions.Caching.Memory;
#endif
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Suban;

public enum InlineMarkKind { Variant, CrossRef, Footnote, Link }

/// <summary>某一段原文内的行内注解区间（按 Unicode 标量值 / Rune 计数）。Start == End 表示脱文插入点。</summary>
public sealed record TextSpan(int Start, int End, InlineMarkKind Kind, string Id, string? SubKind = null)
{
    // 同一处校记跨过分句或标签时，只让最后一片提供键盘入口。
    internal bool HasPin { get; init; } = true;

    /// <summary><see cref="InlineMarkKind.Link"/> 才有：点这几个字去哪里，以及鼠标停上去的说明。</summary>
    public string? Href { get; init; }
    public string? Title { get; init; }
    /// <summary>指向段下派生排盘锚点时填排盘元素 ID 与造序，拦截直跳并在原位切换排盘。</summary>
    public string? CaseTarget { get; init; }
    public int CaseIndex { get; init; }
}

/// <summary>
/// 宿主把正文里的几个字指到别处去（如命例指向段下排盘或站外研读页）。<paramref name="At"/> 是那一段的 <see cref="Block.At"/>，
/// 起止按 Rune 计，在这一段里数。字仍是原文的字，简繁共用；<paramref name="Layer"/> 是图层开关上的名字，一书只用一个。
/// </summary>
public sealed record InlineLink(
    int At, int Start, int End, string Href, string Title, string Layer,
    string? CaseTarget = null, int CaseIndex = 0);

/// <summary>单条校勘异文或疑误记录。</summary>
public sealed record VariantItem(
    string Id,
    int BlockAt,
    int Start,
    int End,
    bool Anchored,
    bool Omission,
    string Verdict,
    string Kind,
    string Base,
    string Compare,
    string Note,
    string Evidence,
    string Context,
    string? CaseKey = null);

/// <summary>本卷命中的一条跨书源流互引摘要。</summary>
public sealed record CrossRefItem(
    string Id,
    string ToBook,
    string Title,
    string By,
    string Era,
    string Says,
    string About,
    string Phrase,
    string CoverUrl,
    string CoverPaper,
    string CoverInk,
    string TargetUrl,
    int CountInVolume);

/// <summary>当前卷/节实际存在的批校图层描述，供前端按书动态生成开关。</summary>
public sealed record LayerInfo(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("tone")] string Tone,
    [property: JsonPropertyName("count")] int Count,
    [property: JsonPropertyName("isAuthor")] bool IsAuthor);

/// <summary>单卷的全部服务端预计算注解。</summary>
public sealed record VolumeAnnotations(
    IReadOnlyDictionary<int, IReadOnlyList<TextSpan>> SpansByBlockAt,
    IReadOnlyDictionary<int, IReadOnlyList<string>> CaseVariantIdsByAt,
    IReadOnlyList<VariantItem> Variants,
    IReadOnlyList<CrossRefItem> CrossRefs,
    IReadOnlyList<FootnoteItem>? Footnotes = null,
    IReadOnlyDictionary<int, IReadOnlyList<string>>? AttachedFootnotesByAt = null,
    IReadOnlyDictionary<int, string>? StandaloneFootnotesByAt = null,
    IReadOnlySet<int>? AbsorbedBlockAts = null,
    IReadOnlyList<FootnoteSection>? FootnoteSections = null)
{
    public IReadOnlyList<FootnoteItem> FootnoteList => Footnotes ?? [];
    public IReadOnlyDictionary<int, IReadOnlyList<string>> AttachedMap => AttachedFootnotesByAt ?? EmptyAttached;
    public IReadOnlyDictionary<int, string> StandaloneMap => StandaloneFootnotesByAt ?? EmptyStandalone;
    public IReadOnlySet<int> AbsorbedSet => AbsorbedBlockAts ?? EmptyAbsorbed;
    public IReadOnlyList<FootnoteSection> SectionList => FootnoteSections ?? [];

    private static readonly IReadOnlyDictionary<int, IReadOnlyList<string>> EmptyAttached = new Dictionary<int, IReadOnlyList<string>>();
    private static readonly IReadOnlyDictionary<int, string> EmptyStandalone = new Dictionary<int, string>();
    private static readonly IReadOnlySet<int> EmptyAbsorbed = new HashSet<int>();

    public static readonly VolumeAnnotations Empty = new(
        new Dictionary<int, IReadOnlyList<TextSpan>>(),
        new Dictionary<int, IReadOnlyList<string>>(),
        [],
        []);

    /// <summary>仅由单卷弹出式注释结果构造卷级注解，供不构建全库 <see cref="AnnotationIndex"/> 的宿主直接复用。</summary>
    public static VolumeAnnotations FromFootnotes(TextbookFootnoteResult fn) =>
        fn.Footnotes.Count == 0
            ? Empty
            : new(
                fn.SpansByBlockAt,
                new Dictionary<int, IReadOnlyList<string>>(),
                [],
                [],
                fn.Footnotes,
                fn.AttachedByAt.Count > 0 ? fn.AttachedByAt : null,
                fn.StandaloneByAt.Count > 0 ? fn.StandaloneByAt : null,
                fn.AbsorbedBlockAts.Count > 0 ? fn.AbsorbedBlockAts : null,
                fn.Sections.Count > 0 ? fn.Sections : null);

#if !SUBAN_CORE
    private readonly Lazy<PreCompressed> _variantsJson = new(() =>
    {
        var dtos = Variants.Select(v => new VariantDto(
            v.Id, v.BlockAt, v.Anchored, v.Omission, v.Verdict, v.Kind,
            v.Base, v.Compare, v.Note, v.Evidence, v.Context)).ToList();
        return PreCompressed.From(SafeJson.Serialize(dtos), CompressionLevel.Optimal);
    });

    public PreCompressed VariantsJson => _variantsJson.Value;
#endif
}

public sealed record VariantDto(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("blockAt")] int BlockAt,
    [property: JsonPropertyName("anchored")] bool Anchored,
    [property: JsonPropertyName("omission")] bool Omission,
    [property: JsonPropertyName("verdict")] string Verdict,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("base")] string Base,
    [property: JsonPropertyName("compare")] string Compare,
    [property: JsonPropertyName("note")] string Note,
    [property: JsonPropertyName("evidence")] string Evidence,
    [property: JsonPropertyName("context")] string Context);

public sealed record CrossRefDto(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("toBook")] string ToBook,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("by")] string By,
    [property: JsonPropertyName("era")] string Era,
    [property: JsonPropertyName("says")] string Says,
    [property: JsonPropertyName("about")] string About,
    [property: JsonPropertyName("phrase")] string Phrase,
    [property: JsonPropertyName("coverUrl")] string CoverUrl,
    [property: JsonPropertyName("coverPaper")] string CoverPaper,
    [property: JsonPropertyName("coverInk")] string CoverInk,
    [property: JsonPropertyName("targetUrl")] string TargetUrl,
    [property: JsonPropertyName("countInVolume")] int CountInVolume);

/// <summary>随阅读页底部 &lt;script type="application/json" id="reader-meta"&gt; 下发的元数据。</summary>
public sealed record ReaderMeta(
    [property: JsonPropertyName("book")] string Book,
    [property: JsonPropertyName("volume")] string Volume,
    [property: JsonPropertyName("inExcerpt")] bool InExcerpt,
    [property: JsonPropertyName("layers")] IReadOnlyList<LayerInfo> Layers,
    [property: JsonPropertyName("variants")] IReadOnlyList<VariantDto> Variants,
    [property: JsonPropertyName("xrefs")] IReadOnlyList<CrossRefDto> XRefs,
    [property: JsonPropertyName("variantsCount")] int VariantsCount = 0,
    [property: JsonPropertyName("variantsUrl"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? VariantsUrl = null,
    [property: JsonPropertyName("footnotes"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<FootnoteDto>? Footnotes = null,
    [property: JsonPropertyName("parallel"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ParallelMetaDto? Parallel = null,
    [property: JsonPropertyName("annotationCredit"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AnnotationCredit = null,
    [property: JsonPropertyName("inlineNoteName"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? InlineNoteName = null,
    [property: JsonPropertyName("annotationModel"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AnnotationModel = null,
    [property: JsonPropertyName("annotationVersion"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AnnotationVersion = null)
{
#if !SUBAN_CORE
    public string ToSafeJson() => SafeJson.Serialize(VariantsUrl is null
        ? this
        : this with { Variants = [] });
#endif
}


/// <summary>注家归属与古籍五色套印映射规则。</summary>
public static class Annotations
{
    private static readonly string[] FallbackTones = ["dai", "qing", "zhe", "zi"];

    public static string AuthorKeyOf(string label)
    {
        if (string.IsNullOrEmpty(label)) return "";
        if (label.StartsWith("原注", StringComparison.Ordinal) || label.StartsWith("原註", StringComparison.Ordinal)) return "yuanzhu";
        if (label.StartsWith("任氏", StringComparison.Ordinal)) return "renshi";
        if (label.StartsWith("呂", StringComparison.Ordinal) || label.StartsWith("吕", StringComparison.Ordinal)) return "lu";
        if (label.StartsWith("丁", StringComparison.Ordinal)) return "ding";
        if (label.StartsWith("楊", StringComparison.Ordinal) || label.StartsWith("杨", StringComparison.Ordinal)) return "yang";
        if (label.StartsWith("虞", StringComparison.Ordinal)) return "yu";
        if (label.StartsWith("王廷光", StringComparison.Ordinal)) return "wangtingguang";
        if (label.StartsWith("李仝", StringComparison.Ordinal)) return "litong";
        if (label.StartsWith("釋曇瑩", StringComparison.Ordinal) || label.StartsWith("释昙莹", StringComparison.Ordinal)
            || label.StartsWith("曇瑩", StringComparison.Ordinal) || label.StartsWith("昙莹", StringComparison.Ordinal))
            return "tanying";
        var head = label.TrimEnd('：', '；', ':', ';', '，', '曰', '日');
        return head.Length > 0 ? $"author_{head}" : "other";
    }

    public static string AuthorLabelOf(string authorKey, string lang, ScriptTables? scripts = null)
    {
        var hans = authorKey switch
        {
            "yuanzhu" => "原注",
            "lu" => "吕曰",
            "ding" => "丁曰",
            "yang" => "杨曰",
            "yu" => "虞曰",
            "wangtingguang" => "王廷光曰",
            "litong" => "李仝曰",
            "tanying" => "释昙莹曰",
            "renshi" => "任氏曰",
            "aside" => "原书按语",
            "inline_note" => "原书注",
            _ when authorKey.StartsWith("author_", StringComparison.Ordinal) => authorKey[7..],
            _ => "附注",
        };
        return scripts is not null && lang == Script.Hant ? scripts.Convert(hans, Script.Hant) : hans;
    }

    public static string ToneOf(string key, int fallbackOrder = 0) => key switch
    {
        "yuanzhu" or "gloss" or "zhu" => "zhu",
        "lu" or "wangtingguang" or "xref" or "dai" => "dai",
        "ding" or "litong" or "variant" or "qing" => "qing",
        "yang" or "aside" or "inline_note" or "inote" or "zhe" => "zhe",
        "yu" or "tanying" or "renshi" or "zi" => "zi",
        _ => FallbackTones[Math.Abs(fallbackOrder) % FallbackTones.Length],
    };

    public static bool HasFixedTone(string key) =>
        key is "yuanzhu" or "lu" or "ding" or "yang" or "yu" or "wangtingguang" or "litong" or "tanying" or "renshi" or "aside" or "inline_note";
}

/// <summary>
/// 按卷读取的注解索引（按简繁两套各一份，随 CatalogSnapshot 一次性构建）。
/// 负责 variants.tsv 校记挂接、跨书互引索引以及面向 ReaderView 的按页切片。
/// </summary>
public sealed partial class AnnotationIndex
{
    private readonly string _lang;
    private readonly ScriptTables _scripts;
    private readonly Func<string, string, VolumeAnnotations> _read;

    private readonly PackedVariants _variants;

    private AnnotationIndex(string lang, ScriptTables scripts, Func<string, string, VolumeAnnotations> read, PackedVariants? variants = null) =>
        (_lang, _scripts, _read, _variants) = (lang, scripts, read, variants ?? PackedVariants.None);

    public static readonly AnnotationIndex Empty = new(Script.Hans, ScriptTables.Load("", ""), (_, _) => VolumeAnnotations.Empty);

    public VolumeAnnotations ForVolume(string bookId, string volumeSlug) => _read(bookId, volumeSlug);

    /// <summary>与书架同步，仅处理本卷。隐藏互引时连同正文入口一起移除，不动原文位置和其他编号。</summary>
    public AnnotationIndex Only(Func<string, bool> sees) => new(_lang, _scripts,
        (bookId, slug) =>
        {
            if (!sees(bookId)) return VolumeAnnotations.Empty;
            var page = ForVolume(bookId, slug);
            if (page.CrossRefs.All(x => sees(x.ToBook))) return page;
            var visible = page.CrossRefs.Where(x => sees(x.ToBook)).ToArray();
            var ids = visible.Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
            var spans = new Dictionary<int, IReadOnlyList<TextSpan>>();
            foreach (var (at, marks) in page.SpansByBlockAt)
            {
                var kept = marks.Where(m => m.Kind != InlineMarkKind.CrossRef || ids.Contains(m.Id)).ToArray();
                if (kept.Length != 0) spans.Add(at, kept);
            }
            return page with { CrossRefs = visible, SpansByBlockAt = spans };
        });

    public string AuthorLabel(string authorKey) => Annotations.AuthorLabelOf(authorKey, _lang, _scripts);

    /// <summary>按卷挂接和缓存，避免每次更新书库都常驻两套全书校记、原文码点和偏移表。</summary>
    public static IReadOnlyDictionary<string, AnnotationIndex> Build(
        IReadOnlyDictionary<string, Library> libraries,
        IReadOnlyDictionary<string, string> texts,
        IReadOnlyList<Link> links,
        IReadOnlyDictionary<string, Finder> finders,
        ScriptTables scripts,
        Func<Book, Volume, IEnumerable<InlineLink>>? inlineLinks = null) =>
        Build(libraries, links, finders, scripts, PackVariants(texts), inlineLinks);

    /// <summary>
    /// 把校记压好。热刷新时给上一份索引和 <paramref name="kept"/>（这部书的校记没变），就接着用上一份压好的。
    /// </summary>
    public static PackedVariants PackVariants(IReadOnlyDictionary<string, string> texts, AnnotationIndex? before = null, Func<string, bool>? kept = null) =>
        new(texts.Keys.Where(path => path.EndsWith("/variants.tsv", StringComparison.Ordinal)).ToDictionary(path => path, path =>
            before is not null && kept is not null && kept(path.Split('/', 2)[0]) && before._variants.Rows.TryGetValue(path, out var had) ? had : Pack(texts[path]), StringComparer.Ordinal));

    /// <summary>校记已经压好的，直接建索引。<paramref name="inlineLinks"/> 照底本的卷给出正文链接，按卷用到时才算。</summary>
    public static IReadOnlyDictionary<string, AnnotationIndex> Build(
        IReadOnlyDictionary<string, Library> libraries,
        IReadOnlyList<Link> links,
        IReadOnlyDictionary<string, Finder> finders,
        ScriptTables scripts,
        PackedVariants variants,
        Func<Book, Volume, IEnumerable<InlineLink>>? inlineLinks = null)
    {
        var books = libraries[Script.Hant].Books.ToDictionary(b => b.Id, StringComparer.Ordinal);
        var finder = finders[Script.Hant];
        var quoted = links.Where(l => l.AllWords.Count > 0).ToLookup(l => l.From, StringComparer.Ordinal);
#if !SUBAN_CORE
        var cache = new MemoryCache(new MemoryCacheOptions { SizeLimit = 24000 });
#endif
        var result = new Dictionary<string, AnnotationIndex>(StringComparer.Ordinal);
        foreach (var (lang, library) in libraries)
        {
            result[lang] = new(lang, scripts, (id, slug) =>
            {
                if (!books.TryGetValue(id, out var book) || book.Volumes.FirstOrDefault(v => v.Slug == slug) is not { } volume)
                    return VolumeAnnotations.Empty;
#if !SUBAN_CORE
                return cache.GetOrCreate((lang, id, slug), entry =>
                {
                    var page = ReadVolume(book, volume, variants.Rows.GetValueOrDefault($"{id}/variants.tsv"),
                        quoted[id], finder, library, lang, scripts, inlineLinks);
                    entry.Size = 1 + page.Variants.Count + page.FootnoteList.Count + page.SpansByBlockAt.Count;
                    return page;
                })!;
#else
                return ReadVolume(book, volume, variants.Rows.GetValueOrDefault($"{id}/variants.tsv"),
                    quoted[id], finder, library, lang, scripts, inlineLinks);
#endif
            }, variants);
        }
        return result;
    }

    // 大书的校记可达四万多行。按相邻卷名压缩，简繁共用，相同卷名的各段仍照原次序读取。
    /// <summary>各书压好的校记，由 <see cref="PackVariants"/> 产出。</summary>
    public sealed class PackedVariants
    {
        internal static readonly PackedVariants None = new(new Dictionary<string, VariantRows>());
        internal PackedVariants(IReadOnlyDictionary<string, VariantRows> rows) => Rows = rows;
        internal IReadOnlyDictionary<string, VariantRows> Rows { get; }
    }

    internal sealed record VariantRows(string Header, List<(string Hint, byte[] Data)> Parts);

    private static VariantRows Pack(string text)
    {
        using var reader = new StringReader(text);
        var header = reader.ReadLine() ?? "";
        var firstIsVolume = header.TrimStart('\uFEFF').Split('\t')[0].Trim() == "卷";
        var rows = new VariantRows(header, []);
        var pending = new StringBuilder();
        var current = "";
        void Flush()
        {
            if (pending.Length == 0) return;
            using var output = new MemoryStream();
            using (var zip = new BrotliStream(output, CompressionLevel.Fastest, leaveOpen: true))
            using (var writer = new StreamWriter(zip, new UTF8Encoding(false)))
                writer.Write(pending);
            rows.Parts.Add((current, output.ToArray()));
            pending.Clear();
        }
        while (reader.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var tab = line.IndexOf('\t');
            var hint = firstIsVolume && tab > 0 ? line[..tab].Trim() : "";
            if (hint != current) Flush();
            current = hint;
            pending.Append(line).Append('\n');
        }
        Flush();
        return rows;
    }

    private static VolumeAnnotations ReadVolume(Book book, Volume volume, VariantRows? tsv,
        IEnumerable<Link> links, Finder finder, Library library, string lang, ScriptTables scripts,
        Func<Book, Volume, IEnumerable<InlineLink>>? inlineLinks)
    {
        var indices = new Dictionary<(string BookId, string VolumeSlug), VolumeTextIndex>();
        VolumeTextIndex Index(Volume vol)
        {
            var key = (book.Id, vol.Slug);
            if (!indices.TryGetValue(key, out var index))
                indices[key] = index = VolumeTextIndex.Create(finder.ForVolume(book, vol), scripts);
            return index;
        }

        var raw = new RawVolumeData();
        if (tsv is not null)
            AttachVariants(book, volume.Slug, tsv, Index, indices, raw, scripts);

        var seq = 0;
        foreach (var link in links)
        {
            var queries = link.AllWords
                .Select(w => NormalizeLetters(scripts.Convert(w, Script.Hans)))
                .Where(q => q.Length > 0)
                .Distinct(StringComparer.Ordinal)
                .OrderByDescending(q => q.Length)
                .ThenBy(q => q, StringComparer.Ordinal)
                .ToArray();
            if (queries.Length == 0) continue;
            var idx = Index(volume);
            var hits = idx.FindAllAny(queries);
            if (hits.Count == 0) continue;
            var xrefId = $"x{++seq}";
            var anchoredCount = 0;
            foreach (var (vStart, vEnd) in hits)
            {
                if (!idx.TryMapSpan(vStart, vEnd, out var block, out var bStart, out var bEnd)) continue;
                if (block is not (Paragraph or Note or Verse or Table or Stanza)) continue;
                raw.AddSpan(block.At, new TextSpan(bStart, bEnd, InlineMarkKind.CrossRef, xrefId));
                anchoredCount++;
            }
            if (anchoredCount > 0)
                raw.CrossRefs.Add(new RawCrossRef(xrefId, link.To, link.Says, anchoredCount));
        }

        // 现代教材弹出式注释按目标简繁体的卷抽取，保证释义字形与字位完全对齐。
        var langBook = library.Find(book.Id);
        var langVolume = langBook?.Volumes.FirstOrDefault(v => v.Slug == volume.Slug);
        var textbookFn = langBook is not null && langVolume is not null
            ? TextbookFootnotes.Extract(langBook, langVolume)
            : TextbookFootnoteResult.Empty;

        foreach (var (at, fnSpans) in textbookFn.SpansByBlockAt)
            foreach (var sp in fnSpans)
                raw.AddSpan(at, sp);

        if (inlineLinks is not null)
            foreach (var l in inlineLinks(book, volume))
                raw.AddSpan(l.At, new(l.Start, l.End, InlineMarkKind.Link, "", l.Layer)
                {
                    Href = l.Href,
                    Title = l.Title,
                    CaseTarget = l.CaseTarget,
                    CaseIndex = l.CaseIndex,
                });

        if (raw.Variants.Count == 0 && raw.SpansByBlockAt.Count == 0 && raw.CrossRefs.Count == 0 && textbookFn.Footnotes.Count == 0)
            return VolumeAnnotations.Empty;
        var variants = raw.Variants.Select(v => ConvertVariant(v, book.Original, lang, scripts)).ToList();
        var xrefs = new List<CrossRefItem>();
        foreach (var x in raw.CrossRefs)
        {
            if (library.Find(x.ToBookId) is not { } target) continue;
            var says = lang == Script.Hans ? x.Says : scripts.Convert(x.Says, Script.Hant);
            xrefs.Add(new CrossRefItem(x.Id, target.Id, target.Title, target.By, target.Era, says,
                target.About, target.Phrase, $"/covers/{target.Id}.svg?v={target.Cover.Hash}",
                target.Cover.Paper, target.Cover.Ink, target.Url, x.CountInVolume));
        }
        var spans = raw.SpansByBlockAt.ToDictionary(kv => kv.Key,
            kv => (IReadOnlyList<TextSpan>)kv.Value.OrderBy(s => s.Start).ThenBy(s => s.End).ToList());
        var caseIds = raw.CaseVariantIdsByAt.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<string>)kv.Value.ToList());
        return new(spans, caseIds, variants, xrefs,
            textbookFn.Footnotes.Count > 0 ? textbookFn.Footnotes : null,
            textbookFn.AttachedByAt.Count > 0 ? textbookFn.AttachedByAt : null,
            textbookFn.StandaloneByAt.Count > 0 ? textbookFn.StandaloneByAt : null,
            textbookFn.AbsorbedBlockAts.Count > 0 ? textbookFn.AbsorbedBlockAts : null,
            textbookFn.Sections.Count > 0 ? textbookFn.Sections : null);
    }

    private static VariantItem ConvertVariant(RawVariant v, string bookOriginal, string lang, ScriptTables scripts)
    {
        string Ours(string s) => string.IsNullOrEmpty(s) ? s : scripts.Convert(s, lang);
        string Text(string s) => string.IsNullOrEmpty(s) || lang == bookOriginal ? s : scripts.Convert(s, lang);
        string VarText(string s) => string.IsNullOrEmpty(s) ? "" : scripts.ConvertVariants(s, lang);

        var (baseText, compareText) = ConvertDiffPair(v.Base, v.Compare, lang, scripts);
        var note = v.Note.Length > 0 ? VarText(v.Note) : "";
        var verdict = Ours(v.Verdict);
        var kind = Ours(v.Kind);
        var evidence = v.Evidence.Length > 0 ? VarText(v.Evidence) : "";
        var context = Text(v.Context);
        return new VariantItem(v.Id, v.BlockAt, v.Start, v.End, v.Anchored, v.Omission, verdict, kind, baseText, compareText, note, evidence, context, v.CaseKey);
    }

    /// <summary>
    /// 异文两本字形转换：若底本与对校本原本不同，但转成目标字体后完全相同，则保留原字，避免出现「底本『干』→对校本『干』」。
    /// </summary>
    public static (string Base, string Compare) ConvertDiffPair(string baseText, string compareText, string lang, ScriptTables scripts)
    {
        var b = string.IsNullOrEmpty(baseText) ? "" : scripts.Convert(baseText, lang);
        var c = string.IsNullOrEmpty(compareText) ? "" : scripts.Convert(compareText, lang);
        if (!string.IsNullOrEmpty(baseText) && !string.IsNullOrEmpty(compareText) && baseText != compareText && b == c)
            return (baseText, compareText);
        return (b, c);
    }

    private static void AttachVariants(
        Book book,
        string requested,
        VariantRows tsv,
        Func<Volume, VolumeTextIndex> index,
        IReadOnlyDictionary<(string BookId, string VolumeSlug), VolumeTextIndex> indices,
        RawVolumeData raw,
        ScriptTables scripts)
    {
        var header = tsv.Header;
        var cols = header.TrimStart('\uFEFF').Split('\t').Select(c => c.Trim()).ToArray();
        int Col(params string[] names) => Array.FindIndex(cols, c => names.Contains(c, StringComparer.Ordinal));

        var iVol = Col("卷");
        var iSec = Col("篇");
        var iBefore = Col("前文");
        var iBase = Col("底本");
        var iCompare = Col("對校本", "对校本");
        var iNote = Col("校語", "校语");
        var iAfter = Col("後文", "后文");
        var iVerdict = Col("判斷", "判断");
        var iEvidence = Col("依據", "依据");

        // 疑误条目型：类别 / 卷? / 篇 / 本书 / 对照 / 说明
        var iCat = Col("类别", "類別");
        var iBookVal = Col("本书", "本書");
        var iRefVal = Col("对照", "對照");
        var iExplain = Col("说明", "說明");

        // 有些书只有前文。缺后文不等于没有校记，同等命中仍只留在校记簿里。
        var isContextMode = iBefore >= 0 && iBase >= 0;
        var isAnomalyMode = !isContextMode && iBookVal >= 0;
        if (!isContextMode && !isAnomalyMode) return;

        var seqByVol = new Dictionary<string, int>(StringComparer.Ordinal);
        var volumeCache = new Dictionary<(string Volume, string Section), List<Volume>>();
        string NextId(string slug)
        {
            seqByVol[slug] = seqByVol.GetValueOrDefault(slug) + 1;
            return $"v{seqByVol[slug]}";
        }

        string Get(string[] parts, int idx) => idx >= 0 && idx < parts.Length ? parts[idx].Trim() : "";

        List<Volume> Candidates(string vol, string section)
        {
            if (!volumeCache.TryGetValue((vol, section), out var found))
                volumeCache[(vol, section)] = found = ResolveVolumes(book, vol, section, scripts);
            return found;
        }

        IEnumerable<string> Lines()
        {
            foreach (var (hint, data) in tsv.Parts)
            {
                // 无法确定卷名时仍在下层逐条核篇题，不能凭相似卷号丢掉校记。
                if (hint.Length != 0 && !Candidates(hint, "").Any(v => v.Slug == requested)) continue;
                using var zip = new BrotliStream(new MemoryStream(data), CompressionMode.Decompress);
                using var reader = new StreamReader(zip, Encoding.UTF8, detectEncodingFromByteOrderMarks: false);
                while (reader.ReadLine() is { } row) yield return row;
            }
        }

        foreach (var line in Lines())
        {
            var parts = line.Split('\t');
            var volHint = Get(parts, iVol);
            var secHint = Get(parts, iSec);
            var candidates = Candidates(volHint, secHint);

            if (!candidates.Any(v => v.Slug == requested)) continue;
            // 同名卷仍须跨卷比对。只在请求卷入选后构造相关卷的临时索引。
            foreach (var candidate in candidates) index(candidate);

            if (isContextMode)
            {
                var before = Get(parts, iBefore);
                var baseVal = Get(parts, iBase);
                var compareVal = Get(parts, iCompare);
                var noteVal = Get(parts, iNote);
                var after = Get(parts, iAfter);
                var verdict = Get(parts, iVerdict);
                var evidence = Get(parts, iEvidence);
                // 影印复核后正文可能已改回对校字。只有明确标作录文误时才尝试这一侧，
                // 先比完整上下文，不把一般异文或“对校本是”当成已改动的原文。
                var correction = (verdict is "錄文誤" or "录文误") && iCompare >= 0 ? compareVal : null;
                var hit = AnchorContext(book, candidates, secHint, before, baseVal, correction, after, indices, scripts);
                var volSlug = hit?.Slug ?? candidates[0].Slug;
                if (volSlug != requested) continue;
                var id = NextId(volSlug);
                var blockAt = hit?.Block.At ?? -1;
                var context = BuildContext(before, hit?.Reading ?? baseVal, after);
                var kind = string.IsNullOrEmpty(verdict) ? "校勘" : verdict;
                raw.Variants.Add(new RawVariant(
                    id, blockAt, hit?.Start ?? 0, hit?.End ?? 0, hit is not null, baseVal.Length == 0,
                    verdict, kind, baseVal, compareVal, noteVal, evidence, context, hit?.Block is Case ? $"case:{blockAt}" : null));
                if (hit?.Block is Case)
                    raw.AddCaseVariant(blockAt, id);
                else if (hit is not null)
                    raw.AddSpan(blockAt, new TextSpan(hit.Start, hit.End, InlineMarkKind.Variant, id,
                        hit.Start == hit.End ? "omit" : "base"));
            }
            else
            {
                var cat = Get(parts, iCat);
                var bookVal = Get(parts, iBookVal);
                var refVal = Get(parts, iRefVal);
                var explain = Get(parts, iExplain);
                var kind = string.IsNullOrEmpty(cat) ? "疑误" : cat;

                var placed = TryAnchorAnomaly(book, candidates, secHint, bookVal, indices, scripts,
                    out var targetVol, out var block, out var bStart, out var bEnd);
                var volSlug = placed ? targetVol!.Slug : candidates[0].Slug;
                if (volSlug != requested) continue;
                var id = NextId(volSlug);
                var blockAt = placed ? block!.At : -1;
                var isCase = placed && block is Case;

                raw.Variants.Add(new RawVariant(
                    id, blockAt, bStart, bEnd, placed, false,
                    kind, kind, bookVal, refVal, "", explain, bookVal, isCase ? $"case:{blockAt}" : null));

                if (placed && block is Case)
                    raw.AddCaseVariant(blockAt, id);
                else if (placed && block is Paragraph or Note or Verse or Table or Stanza)
                    raw.AddSpan(blockAt, new TextSpan(bStart, bEnd, InlineMarkKind.Variant, id, "anomaly"));
            }
        }
    }

    private static string BuildContext(string before, string baseVal, string after) =>
        baseVal.Length > 0 ? $"{before}【{baseVal}】{after}" : $"{before}∨{after}";

    private static List<Volume> ResolveVolumes(Book book, string volHint, string secHint, ScriptTables scripts)
    {
        if (book.Volumes.Count == 1) return [book.Volumes[0]];
        if (!string.IsNullOrEmpty(volHint))
        {
            var hint = NormalizeSpace(scripts.Convert(volHint, Script.Hans));
            var titles = book.Volumes.Select(v => (Volume: v, Title: NormalizeSpace(scripts.Convert(v.Title, Script.Hans)))).ToList();
            var exact = titles.Where(p => p.Title == hint).Select(p => p.Volume).ToList();
            if (exact.Count > 0) return exact;

            // 「卷一」不是「卷十一」，「素问卷三」也不是「灵枢卷三」。
            var digits = ExtractNumber(hint);
            var matched = new List<Volume>();
            foreach (var (v, title) in titles)
            {
                if (digits is null)
                {
                    if (title.Contains(hint, StringComparison.Ordinal) || hint.Contains(title, StringComparison.Ordinal))
                        matched.Add(v);
                    continue;
                }
                var number = ExtractNumber(title) ?? (int.TryParse(v.Slug, out var n) ? n : (int?)null);
                if (number == digits
                    && (!hint.Contains("灵枢") || title.Contains("灵枢") || v.Slug.Contains("lingshu"))
                    && (!hint.Contains("素问") || title.Contains("素问") || v.Slug.Contains("suwen")))
                    matched.Add(v);
            }
            if (matched.Count > 0) return matched;
        }

        if (!string.IsNullOrEmpty(secHint))
        {
            var section = NormalizeLetters(scripts.Convert(secHint, Script.Hans));
            var exact = book.Volumes.Where(v => v.Headings.Any(h =>
                NormalizeLetters(scripts.Convert(h.Text, Script.Hans)) == section)).ToList();
            if (exact.Count > 0) return exact;
        }
        return [.. book.Volumes];
    }

    private sealed record ContextAnchor(string Slug, Block Block, int Start, int End, string Reading);

    private static ContextAnchor? AnchorContext(
        Book book,
        IReadOnlyList<Volume> candidates,
        string secHint,
        string before,
        string baseVal,
        string? correction,
        string after,
        IReadOnlyDictionary<(string BookId, string VolumeSlug), VolumeTextIndex> indices,
        ScriptTables scripts)
    {
        string Letters(string text) => NormalizeLetters(scripts.Convert(text, Script.Hans));
        var p = Letters(before);
        var a = Letters(after);
        var readings = new List<(string Text, string Letters)>(2);
        if (correction is not null && correction != baseVal) readings.Add((correction, Letters(correction)));
        readings.Add((baseVal, Letters(baseVal)));

        // 同一窗口内先查已订正的字，再查原录。两侧都不合才缩窄窗口。
        var patterns = new List<(string Query, int Offset, int Length, string Reading)>();
        void AddPatterns(string pre, string post, bool requireText = false)
        {
            foreach (var (text, letters) in readings)
            {
                if (letters.Length == 0 && requireText) continue;
                // 改回时删掉衍字，只凭两边完整相接且各有至少三个字才标出原处。
                if (text.Length == 0 && baseVal.Length > 0 && (pre != p || post != a
                    || p.EnumerateRunes().Count() < 3 || a.EnumerateRunes().Count() < 3)) continue;
                var query = pre + letters + post;
                if (query.EnumerateRunes().Count() < 3) continue;
                if (!patterns.Any(x => x.Query == query && x.Offset == pre.Length && x.Length == letters.Length
                    && (letters.Length > 0 || x.Reading == text)))
                    patterns.Add((query, pre.Length, letters.Length, text));
            }
        }

        AddPatterns(p, a);
        AddPatterns(Tail(p, 6), Head(a, 6));
        AddPatterns(Tail(p, 4), Head(a, 4));
        if (p.EnumerateRunes().Count() >= 3) AddPatterns(Tail(p, 6), "", requireText: true);
        if (a.EnumerateRunes().Count() >= 3) AddPatterns("", Head(a, 6), requireText: true);
        if (baseVal.Length == 0 && p.EnumerateRunes().Count() >= 4) AddPatterns(Tail(p, 6), Head(a, 2));

        var secNorm = Letters(secHint);

        // 先在所有候选卷找完整上下文。命例按块挂接，正文保留字位；同等证据不猜。
        foreach (var (query, baseOff, baseLen, reading) in patterns)
        {
            ContextAnchor? best = null;
            var bestScore = -1;
            var ambiguous = false;
            foreach (var vol in candidates)
            {
                var idx = indices[(book.Id, vol.Slug)];
                var (minRune, maxRune) = secNorm.Length > 0 ? idx.SectionRange(secNorm) : (0, idx.RuneCount);
                var hits = idx.FindAll(query, overlaps: true);
                foreach (var hit in hits)
                {
                    var (vStart, vEnd) = idx.SliceSubspan(hit.LetterIndex, baseOff, baseLen);
                    if (baseLen == 0 && reading.Length > 0
                        && !idx.TryMatchLiteral(hit.LetterIndex + baseOff, reading, out vStart, out vEnd)) continue;
                    if (vStart < minRune || vStart >= maxRune
                        || !idx.TryMapSpan(vStart, vEnd, out var block, out var start, out var end)
                        || block is not (Paragraph or Note or Verse or Table or Stanza or Case)) continue;
                    // 《伤寒论》卷二起同句常在「子目」和「本文」各出现一次。
                    // 该书校勘说明明确只比经文和方，不能把校记挂到篇首提纲上。
                    if (book.Id == "shanghanlun" && secNorm != "子目" && idx.InOutline(vStart)) continue;
                    var score = candidates.Count == 1 && hits.Count == 1
                        ? 0 : ScoreContext(idx, vStart, vEnd, before, after, scripts);
                    if (score < bestScore) continue;
                    if (score == bestScore) { ambiguous = true; continue; }
                    bestScore = score;
                    ambiguous = false;
                    best = new ContextAnchor(vol.Slug, block, start, end, reading);
                }
            }
            if (best is not null) return ambiguous ? null : best;
        }
        return null;
    }

    private static bool TryAnchorAnomaly(
        Book book,
        IReadOnlyList<Volume> candidates,
        string secHint,
        string bookVal,
        IReadOnlyDictionary<(string BookId, string VolumeSlug), VolumeTextIndex> indices,
        ScriptTables scripts,
        out Volume? matchedVol,
        out Block? matchedBlock,
        out int bStart,
        out int bEnd)
    {
        matchedVol = null;
        matchedBlock = null;
        bStart = 0;
        bEnd = 0;

        if (string.IsNullOrWhiteSpace(bookVal)) return false;
        var secNorm = string.IsNullOrEmpty(secHint) ? "" : NormalizeLetters(scripts.Convert(secHint, Script.Hans));

        // 1. 若形如「甲子 乙丑 丙寅 丁卯 / ...」优先匹配 Case 块
        var q = NormalizeLetters(scripts.Convert(bookVal, Script.Hans));
        var slashParts = bookVal.Split('/', 2, StringSplitOptions.TrimEntries);
        var pillarsNorm = NormalizeLetters(scripts.Convert(slashParts[0], Script.Hans));
        var luckNorm = slashParts.Length > 1 ? NormalizeLetters(scripts.Convert(slashParts[1], Script.Hans)) : "";

        // 多处相同不能任取首处。先认完整命例，只有没有命例候选时才找散文。
        var cases = new List<(Volume Volume, Block Block, int Start, int End)>();
        var passages = new List<(Volume Volume, Block Block, int Start, int End)>();
        foreach (var vol in candidates)
        {
            var idx = indices[(book.Id, vol.Slug)];
            var (minRune, maxRune) = secNorm.Length > 0 ? idx.SectionRange(secNorm) : (0, idx.RuneCount);
            if (pillarsNorm.Length == 8)
            {
                foreach (var c in vol.Blocks.OfType<Case>())
                {
                    if (c.At < minRune || c.At >= maxRune) continue;
                    var cPillars = NormalizeLetters(scripts.Convert(string.Concat(c.Pillars), Script.Hans));
                    if (cPillars != pillarsNorm) continue;
                    if (luckNorm.Length > 0)
                    {
                        var cLuck = NormalizeLetters(scripts.Convert(string.Concat(c.Luck), Script.Hans));
                        if (cLuck.Length == 0 || (!cLuck.Contains(luckNorm, StringComparison.Ordinal)
                            && !luckNorm.Contains(cLuck, StringComparison.Ordinal))) continue;
                    }
                    cases.Add((vol, c, 0, 0));
                    if (cases.Count > 1) return false;
                }
            }

            if (cases.Count != 0 || passages.Count > 1 || q.EnumerateRunes().Count() < 3) continue;
            foreach (var hit in idx.FindAll(q, overlaps: true))
            {
                if (hit.Start < minRune || hit.End > maxRune
                    || !idx.TryMapSpan(hit.Start, hit.End, out var block, out var s, out var e)
                    || block is not (Paragraph or Note or Verse or Table or Stanza)) continue;
                passages.Add((vol, block, s, e));
                if (passages.Count > 1) break;
            }
        }
        var found = cases.Count > 0 ? cases : passages;
        if (found.Count != 1) return false;
        (matchedVol, matchedBlock, bStart, bEnd) = found[0];
        return true;
    }

    private static int ScoreContext(VolumeTextIndex idx, int vStart, int vEnd, string before, string after, ScriptTables scripts)
    {
        // 只对紧贴底本的上下文加分。两个近邻出现相同的字时，整窗 Contains 会把它们混在一起。
        var left = Math.Max(0, vStart - before.EnumerateRunes().Count());
        var right = Math.Min(idx.RuneCount, vEnd + after.EnumerateRunes().Count());
        var score = 0;
        if (before.Length > 0 && scripts.Convert(string.Concat(idx.Runes[left..vStart]), Script.Hans) == scripts.Convert(before, Script.Hans)) score++;
        if (after.Length > 0 && scripts.Convert(string.Concat(idx.Runes[vEnd..right]), Script.Hans) == scripts.Convert(after, Script.Hans)) score++;
        return score;
    }

    private static string Head(string s, int n) => string.Concat(s.EnumerateRunes().Take(n));
    private static string Tail(string s, int n) => string.Concat(s.EnumerateRunes().TakeLast(n));

    internal static string NormalizeLetters(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var r in text.EnumerateRunes())
            if (Rune.IsLetterOrDigit(r)) sb.Append(r);
        return sb.ToString();
    }

    private static string NormalizeSpace(string text) => Regex.Replace(text, @"\s+", "");

    private static int? ExtractNumber(string s)
    {
        // 书名或篇名也可能带数字，优先取紧跟在「卷」后面的数。
        var volume = VolumeNumber().Match(s);
        if (volume.Success) s = volume.Groups[1].Value;
        var d = DigitRun().Match(s);
        if (d.Success && int.TryParse(d.Value, CultureInfo.InvariantCulture, out var num)) return num;
        var c = ChineseNumRun().Match(s);
        return c.Success ? ParseChineseNumber(c.Value) : null;
    }

    private static int? ParseChineseNumber(string s)
    {
        var total = 0;
        var current = 0;
        foreach (var ch in s)
        {
            var v = ch switch
            {
                '零' or '〇' => 0,
                '一' => 1, '二' or '两' => 2, '三' => 3, '四' => 4, '五' => 5,
                '六' => 6, '七' => 7, '八' => 8, '九' => 9,
                '十' => 10, '百' => 100, '千' => 1000,
                _ => -1,
            };
            if (v < 0) return null;
            if (v >= 10)
            {
                if (current > 9 || total > 9999) return null;
                total += (current == 0 ? 1 : current) * v;
                current = 0;
            }
            else
            {
                if (current > 9999) return null;
                current = current * 10 + v;
            }
        }
        return total + current;
    }

    [GeneratedRegex(@"\d+")]
    private static partial Regex DigitRun();

    [GeneratedRegex(@"卷第?(\d+|[一二三四五六七八九十百千零〇两]+)")]
    private static partial Regex VolumeNumber();

    [GeneratedRegex(@"[一二三四五六七八九十百千零〇两]+")]
    private static partial Regex ChineseNumRun();

    private sealed record RawVariant(
        string Id, int BlockAt, int Start, int End, bool Anchored, bool Omission,
        string Verdict, string Kind, string Base, string Compare, string Note, string Evidence, string Context, string? CaseKey);

    private sealed record RawCrossRef(string Id, string ToBookId, string Says, int CountInVolume);

    private sealed class RawVolumeData
    {
        public Dictionary<int, List<TextSpan>> SpansByBlockAt { get; } = [];
        public Dictionary<int, List<string>> CaseVariantIdsByAt { get; } = [];
        public List<RawVariant> Variants { get; } = [];
        public List<RawCrossRef> CrossRefs { get; } = [];

        public void AddSpan(int blockAt, TextSpan span)
        {
            if (!SpansByBlockAt.TryGetValue(blockAt, out var list))
                SpansByBlockAt[blockAt] = list = [];
            list.Add(span);
        }

        public void AddCaseVariant(int blockAt, string id)
        {
            if (!CaseVariantIdsByAt.TryGetValue(blockAt, out var list))
                CaseVariantIdsByAt[blockAt] = list = [];
            list.Add(id);
        }
    }

    private sealed class VolumeTextIndex
    {
        private readonly Block[] _placedBlocks;
        private readonly int[] _blockEnds;
        private readonly (string NormTitle, int StartRune, int EndRune)[] _sections;
        private readonly int[] _letterRuneAt;

        public Rune[] Runes { get; }
        public string Letters { get; }
        public int RuneCount => Runes.Length;

        private VolumeTextIndex(
            Rune[] runes,
            string letters,
            int[] letterRuneAt,
            Block[] placedBlocks,
            int[] blockEnds,
            (string, int, int)[] sections)
        {
            Runes = runes;
            Letters = letters;
            _letterRuneAt = letterRuneAt;
            _placedBlocks = placedBlocks;
            _blockEnds = blockEnds;
            _sections = sections;
        }

        public static VolumeTextIndex Create(Finder.Page page, ScriptTables scripts)
        {
            var volume = page.Volume;
            var runes = page.Runes;
            var placed = volume.Blocks.Where(b => b.At >= 0).ToArray();
            var ends = placed.Select(b => b.At + Library.PlainText(b).EnumerateRunes().Count()).ToArray();

            var heads = placed.OfType<Heading>().ToArray();
            var sections = new List<(string, int, int)>(heads.Length);
            for (var i = 0; i < heads.Length; i++)
            {
                var start = heads[i].At;
                var end = runes.Length;
                for (var j = i + 1; j < heads.Length; j++)
                {
                    if (heads[j].Level <= heads[i].Level)
                    {
                        end = heads[j].At;
                        break;
                    }
                }
                sections.Add((NormalizeLetters(scripts.Convert(heads[i].Text, Script.Hans)), start, end));
            }

            return new VolumeTextIndex(runes, page.Letters, page.At, placed, ends, [.. sections]);
        }

        public bool InOutline(int at) =>
            _sections.Any(s => s.NormTitle == "子目" && s.StartRune <= at && at < s.EndRune);

        public (int Start, int End) SectionRange(string normSection)
        {
            foreach (var (title, start, end) in _sections)
                if (title == normSection) return (start, end);
            foreach (var (title, start, end) in _sections)
                if (title.Contains(normSection, StringComparison.Ordinal) || normSection.Contains(title, StringComparison.Ordinal))
                    return (start, end);
            return (0, RuneCount);
        }

        public List<(int Start, int End, int LetterIndex)> FindAll(string normQuery, bool overlaps = false)
        {
            var hits = new List<(int, int, int)>();
            if (normQuery.Length == 0) return hits;
            var step = overlaps ? 1 : normQuery.Length;
            for (var i = Letters.IndexOf(normQuery, StringComparison.Ordinal); i >= 0; i = Letters.IndexOf(normQuery, i + step, StringComparison.Ordinal))
            {
                var start = _letterRuneAt[i];
                var end = _letterRuneAt[i + normQuery.Length - 1] + 1;
                hits.Add((start, end, i));
            }
            return hits;
        }

        public List<(int Start, int End)> FindAllAny(IReadOnlyList<string> normQueries)
        {
            var spans = Finder.FindNonOverlappingInLetters(Letters, normQueries);
            if (spans.Count == 0) return [];
            var hits = new List<(int, int)>(spans.Count);
            foreach (var (s, e) in spans)
                hits.Add((_letterRuneAt[s], _letterRuneAt[e - 1] + 1));
            return hits;
        }

        public (int VStart, int VEnd) SliceSubspan(int letterIndex, int baseOff, int baseLen)
        {
            if (baseLen == 0)
            {
                var pos = baseOff > 0
                    ? _letterRuneAt[letterIndex + baseOff - 1] + 1
                    : _letterRuneAt[letterIndex];
                return (pos, pos);
            }
            var start = _letterRuneAt[letterIndex + baseOff];
            var end = _letterRuneAt[letterIndex + baseOff + baseLen - 1] + 1;
            return (start, end);
        }

        // 检索索引略过标点和缺字框。原书里的「□」「〓」各占一字，不能当成零宽脱文。
        public bool TryMatchLiteral(int gap, string text, out int start, out int end)
        {
            start = end = 0;
            var left = gap > 0 ? _letterRuneAt[gap - 1] + 1 : 0;
            var right = gap < _letterRuneAt.Length ? _letterRuneAt[gap] : RuneCount;
            var between = Runes.AsSpan(left, right - left);
            var needle = text.EnumerateRunes().ToArray();
            var i = between.IndexOf(needle);
            if (i < 0 || between[(i + 1)..].IndexOf(needle) >= 0) return false;
            start = left + i;
            end = start + needle.Length;
            return true;
        }

        public bool TryMapSpan(int vStart, int vEnd, out Block? block, out int blockStart, out int blockEnd)
        {
            block = null;
            blockStart = 0;
            blockEnd = 0;
            if (_placedBlocks.Length == 0 || vStart < 0 || vStart > RuneCount) return false;

            // 二分查找第一个 At <= vStart 的段
            int lo = 0, hi = _placedBlocks.Length - 1, found = -1;
            while (lo <= hi)
            {
                var mid = lo + ((hi - lo) >> 1);
                if (_placedBlocks[mid].At <= vStart) { found = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            if (found < 0) return false;

            var b = _placedBlocks[found];
            var end = _blockEnds[found];
            if (vStart > end || vEnd > end) return false;
            block = b;
            blockStart = vStart - b.At;
            blockEnd = vEnd - b.At;
            return true;
        }
    }
}

/// <summary>
/// 零字符偏移行内 HTML 渲染器：
/// 把行内括号夹注（.inote）、校勘异文（.vref）与跨书互引（.xref）按合法树形嵌套输出，
/// 所有 button[data-ui="1"] 均为不含文本节点的空元素，保证剥除标签后与原文逐字完全一致。
/// </summary>
public static partial class InlineHtmlRenderer
{
    [GeneratedRegex("（[^（）]+）")]
    private static partial Regex InlineParen();

    [GeneratedRegex(@"(?<=[，。；？！、：])(?=[^”’」』）\u2460-\u2473\u3251-\u325F\u32B1-\u32BF\u2776-\u277F\n])")]
    private static partial Regex ClauseSplit();

    // 节选可以截断原文，两端都保留。分句和注家标签连续排版时，边界上的脱文只交给后半。
    // 表格相邻格间另有分隔符占一字，格末脱文仍属于本格。
    public static IReadOnlyList<TextSpan> Slice(
        IReadOnlyList<TextSpan> spans, int offset, int length, bool last = true, bool separatorAfter = false)
    {
        if (spans.Count == 0) return [];
        var end = offset + length;
        List<TextSpan>? result = null;
        foreach (var s in spans)
        {
            if (s.Start == s.End)
            {
                if (s.Start < offset || s.Start > end || (!last && !separatorAfter && s.Start == end)) continue;
            }
            else if (s.End <= offset || s.Start >= end) continue;
            (result ??= []).Add(s with
            {
                Start = Math.Max(0, s.Start - offset),
                End = Math.Min(length, s.End - offset),
                HasPin = s.HasPin && (last || s.End <= end),
            });
        }
        return result ?? (IReadOnlyList<TextSpan>)[];
    }

    public static string RenderVerse(
        string text,
        IReadOnlyList<TextSpan> spans,
        HtmlEncoder encoder,
        ref int inlineNoteSeq,
        bool allowInlineNotes = true,
        IReadOnlyDictionary<string, FootnoteItem>? footnotes = null,
        bool allowRuby = false,
        string inlineNoteLabel = "原书夹注")
    {
        if (text.Contains('（'))
            return $"<span>{Render(text, spans, encoder, ref inlineNoteSeq, allowInlineNotes: allowInlineNotes, footnotes: footnotes, allowRuby: allowRuby, inlineNoteLabel: inlineNoteLabel)}</span>";

        var clauses = ClauseSplit().Split(text);
        var sb = new StringBuilder(text.Length * 2);
        var offset = 0;
        for (var i = 0; i < clauses.Length; i++)
        {
            var clause = clauses[i];
            var len = clause.EnumerateRunes().Count();
            var sub = Slice(spans, offset, len, last: i == clauses.Length - 1);
            sb.Append("<span>").Append(Render(clause, sub, encoder, ref inlineNoteSeq, allowInlineNotes: false, footnotes: footnotes, allowRuby: allowRuby, inlineNoteLabel: inlineNoteLabel)).Append("</span>");
            offset += len;
        }
        return sb.ToString();
    }

    public static string Render(
        string text,
        IReadOnlyList<TextSpan> spans,
        HtmlEncoder encoder,
        ref int inlineNoteSeq,
        bool allowInlineNotes = true,
        bool allowMath = false,
        IReadOnlyDictionary<string, FootnoteItem>? footnotes = null,
        bool allowRuby = false,
        string inlineNoteLabel = "原书夹注")
    {
        var hasParens = allowInlineNotes && text.Contains('（');
        var maths = allowMath ? MathSyntax.FindSpans(text) : [];
        var rubies = allowRuby ? RubySyntax.FindSpans(text) : [];
        if (!hasParens && spans.Count == 0 && maths.Count == 0 && rubies.Count == 0) return Encode(text, encoder);

        // 正则按 UTF-16 切，存储位置按 Rune 计。仅给有标记的段落建一次边界表。
        int[]? offsets = null;
        if (text.AsSpan().IndexOfAnyInRange('\uD800', '\uDFFF') >= 0)
        {
            offsets = new int[text.EnumerateRunes().Count() + 1];
            var i = 0;
            foreach (var rune in text.EnumerateRunes())
            {
                offsets[i + 1] = offsets[i] + rune.Utf16SequenceLength;
                i++;
            }
        }
        int CharAt(int rune) => offsets is null ? rune : offsets[rune];
        int RuneAt(int pos) => offsets is null ? pos : Array.BinarySearch(offsets, pos);
        var length = RuneAt(text.Length);
        var cuts = new SortedSet<int> { 0, length };
        foreach (var ms in maths)
        {
            cuts.Add(ms.StartRune);
            cuts.Add(ms.EndRune);
        }

        // 行内弹出旁注/提示（SubKind == "side"）与不和公式/脚注冲突的注音区间优先于普通括号夹注，
        // 避免古典文体里注音括号与旁注括号永远被 .inote 吞掉。
        var sideFnSpans = new List<(int Start, int End, TextSpan Span, FootnoteItem? Item)>();
        foreach (var s in spans)
        {
            if (s.Start < 0 || s.End > length || s.Start >= s.End) continue;
            if (s.Kind != InlineMarkKind.Footnote || s.SubKind != "side") continue;
            if (sideFnSpans.Any(f => s.Start < f.End && s.End > f.Start)) continue;
            FootnoteItem? item = null;
            footnotes?.TryGetValue(s.Id, out item);
            sideFnSpans.Add((s.Start, s.End, s, item));
        }

        var validRubies = rubies.Where(r =>
            !maths.Any(m => r.Start < m.EndRune && r.End > m.StartRune)
            && !spans.Any(s => s.Start >= 0 && s.End <= length && s.Kind == InlineMarkKind.Footnote && s.End > s.Start && r.Start < s.End && r.End > s.Start)).ToList();

        var notes = new List<(int Start, int End)>();
        if (hasParens)
        {
            foreach (Match match in InlineParen().Matches(text))
            {
                var start = RuneAt(match.Index);
                var end = RuneAt(match.Index + match.Length);
                // 公式内部的全角括号属于公式本身，不折叠为古籍夹注。
                if (maths.Any(ms => start < ms.EndRune && end > ms.StartRune)) continue;
                // 注音括号与弹出旁注括号交给各自渲染，从夹注候选里剔除。
                if (validRubies.Any(r => start < r.End && end > r.Start)) continue;
                if (sideFnSpans.Any(f => start < f.End && end > f.Start)) continue;
                notes.Add((start, end));
                cuts.Add(start);
                cuts.Add(end);
            }
        }

        // 弹出注释区间（fnref）：按起止位置有序排布，外包于行内公式之外以保持严格树形嵌套。
        var fnSpans = new List<(int Start, int End, TextSpan Span, FootnoteItem? Item)>(sideFnSpans);
        foreach (var f in fnSpans)
        {
            cuts.Add(f.Start);
            cuts.Add(f.End);
        }
        var marks = new List<(TextSpan Span, int PinAt)>();
        foreach (var s in spans)
        {
            if (s.Start < 0 || s.End > length || s.Start > s.End) continue;
            if (s.Kind == InlineMarkKind.Footnote && s.End > s.Start)
            {
                // 避免与已收的夹注或弹出注释交叉
                if (notes.Any(n => s.Start < n.End && s.End > n.Start)) continue;
                if (fnSpans.Any(f => s.Start < f.End && s.End > f.Start)) continue;
                FootnoteItem? item = null;
                footnotes?.TryGetValue(s.Id, out item);
                fnSpans.Add((s.Start, s.End, s, item));
                cuts.Add(s.Start);
                cuts.Add(s.End);
                continue;
            }
            cuts.Add(s.Start);
            cuts.Add(s.End);
            var pinAt = s.End;
            foreach (var note in notes)
                if (s.Start < note.Start && s.End > note.Start && s.End <= note.End)
                    pinAt = note.Start;
            marks.Add((s, pinAt));
        }
        fnSpans.Sort((a, b) => a.Start.CompareTo(b.Start));

        // 注音整个让开夹注、公式和脚注，任何重叠都退回括号原样，不冒交叉嵌套的险。
        var ruby = new Queue<RubySpan>(validRubies.Where(r =>
            !notes.Any(n => r.Start < n.End && r.End > n.Start)
            && !maths.Any(m => r.Start < m.EndRune && r.End > m.StartRune)
            && !fnSpans.Any(f => r.Start < f.End && r.End > f.Start)));
        foreach (var r in ruby)
            cuts.UnionWith([r.Start, r.Open, r.Open + 1, r.End - 1, r.End]);

        var html = new StringBuilder(text.Length * 2);
        var points = cuts.ToArray();
        var noteIndex = 0;
        var fnIndex = 0;
        var mathIndex = 0;
        for (var i = 0; i < points.Length; i++)
        {
            var at = points[i];
            if (ruby.TryPeek(out var rb))
            {
                if (at == rb.Open + 1 || at == rb.End - 1) html.Append(at == rb.Open + 1 ? "</rp>" : "</rt>");
                else if (at == rb.End)
                {
                    html.Append("</rp></ruby>");
                    ruby.Dequeue();
                }
            }
            if (mathIndex < maths.Count && at == maths[mathIndex].EndRune)
            {
                html.Append("</span><span class=\"math-render\" data-ui=\"1\" aria-hidden=\"true\"></span></span>");
                mathIndex++;
            }
            if (fnIndex < fnSpans.Count && at == fnSpans[fnIndex].End)
            {
                var (_, _, fnSpan, item) = fnSpans[fnIndex];
                var isSide = fnSpan.SubKind == "side";
                var displayMark = item?.DisplayMark ?? text[CharAt(fnSpan.Start)..CharAt(fnSpan.End)];
                var ariaLabel = item is null
                    ? "查看注释"
                    : isSide ? $"查看{item.Label}" : $"查看{item.Label} {item.Marker}";
                html.Append("</span><button type=\"button\" class=\"")
                    .Append(isSide ? "fnref-pin fnref-pill" : "fnref-pin")
                    .Append("\" data-ui=\"1\" data-mark=\"").Append(encoder.Encode(displayMark))
                    .Append("\" aria-expanded=\"false\" aria-label=\"").Append(encoder.Encode(ariaLabel))
                    .Append("\"></button></span>");
                fnIndex++;
            }
            if (noteIndex < notes.Count && at == notes[noteIndex].End)
            {
                html.Append("</span><button type=\"button\" class=\"inote-pin\" data-ui=\"1\" aria-expanded=\"false\" aria-label=\"展开").Append(encoder.Encode(inlineNoteLabel)).Append("\"></button></span>");
                noteIndex++;
            }
            foreach (var (s, _) in marks)
                if (s.Start == at && s.End == at)
                    html.Append("<span class=\"vref vref-omit\" data-vid=\"").Append(encoder.Encode(s.Id))
                        .Append("\"><button type=\"button\" class=\"vref-pin\" data-ui=\"1\" aria-expanded=\"false\" aria-label=\"查看校记\"></button></span>");
            if (noteIndex < notes.Count && at == notes[noteIndex].Start)
                html.Append("<span class=\"inote\" data-nid=\"n").Append(++inlineNoteSeq)
                    .Append("\" data-nlen=\"").Append(notes[noteIndex].End - at - 2).Append("\"><span class=\"inote-raw\">");
            if (fnIndex < fnSpans.Count && at == fnSpans[fnIndex].Start)
            {
                var (_, _, fnSpan, item) = fnSpans[fnIndex];
                var isSide = fnSpan.SubKind == "side";
                html.Append(isSide ? "<span class=\"fnref fnref-side\" data-fnid=\"" : "<span class=\"fnref\" data-fnid=\"")
                    .Append(encoder.Encode(fnSpan.Id))
                    .Append("\" data-fnlayer=\"").Append(encoder.Encode(item?.Layer ?? "footnote"))
                    .Append("\" data-tone=\"").Append(encoder.Encode(item?.Tone ?? "zhe"))
                    .Append("\"><span class=\"fnref-raw\">");
            }
            if (mathIndex < maths.Count && at == maths[mathIndex].StartRune)
            {
                var ms = maths[mathIndex];
                html.Append(ms.Display ? "<span class=\"math math-display\" data-tex=\"" : "<span class=\"math math-inline\" data-tex=\"")
                    .Append(encoder.Encode(ms.Tex)).Append("\"><span class=\"math-raw\">");
            }

            if (ruby.TryPeek(out rb))
            {
                if (at == rb.Start) html.Append("<ruby>");
                else if (at == rb.Open || at == rb.End - 1) html.Append("<rp>");
                else if (at == rb.Open + 1) html.Append("<rt>");
            }

            if (i + 1 == points.Length) break;
            var next = points[i + 1];
            foreach (var (s, _) in marks)
            {
                if (s.Start > at || s.End < next) continue;
                if (s.Kind == InlineMarkKind.Link)
                {
                    if (!string.IsNullOrEmpty(s.CaseTarget))
                        html.Append("<a class=\"text-link case-ref\" href=\"").Append(encoder.Encode(s.Href ?? $"#{s.CaseTarget}"))
                            .Append("\" data-case-target=\"").Append(encoder.Encode(s.CaseTarget))
                            .Append("\" data-case-idx=\"").Append(s.CaseIndex)
                            .Append("\" title=\"").Append(encoder.Encode(s.Title ?? "")).Append("\">");
                    else
                        html.Append("<a class=\"text-link\" href=\"").Append(encoder.Encode(s.Href ?? ""))
                            .Append("\" title=\"").Append(encoder.Encode(s.Title ?? "")).Append("\">");
                }
                else if (s.Kind == InlineMarkKind.Variant)
                    html.Append("<span class=\"vref\" data-vid=\"").Append(encoder.Encode(s.Id))
                        .Append("\" data-vkind=\"").Append(encoder.Encode(s.SubKind ?? "base")).Append("\">");
                else
                    html.Append("<span class=\"xref\" data-xid=\"").Append(encoder.Encode(s.Id)).Append("\">");
            }
            html.Append(Encode(text[CharAt(at)..CharAt(next)], encoder));
            for (var j = marks.Count - 1; j >= 0; j--)
            {
                var (s, pinAt) = marks[j];
                if (s.Start > at || s.End < next) continue;
                if (s.Kind == InlineMarkKind.Link) { html.Append("</a>"); continue; }
                if (s.HasPin && next == pinAt)
                    html.Append(s.Kind == InlineMarkKind.Variant
                        ? "<button type=\"button\" class=\"vref-pin\" data-ui=\"1\" aria-expanded=\"false\" aria-label=\"查看校勘异文\"></button>"
                        : "<button type=\"button\" class=\"xref-pin\" data-ui=\"1\" aria-expanded=\"false\" aria-label=\"查看跨书互引\"></button>");
                html.Append("</span>");
            }
        }
        return html.ToString();
    }

    /// <summary>
    /// 引诗逐行写「&gt; 」时，续行的记号已随底稿计入字位，不能删；包起来收掉，读者看不到，划线也不会带上。
    /// </summary>
    public static string HideQuoteMarks(string html) =>
        html.Contains("\n&gt;", StringComparison.Ordinal) ? QuoteMark().Replace(html, "<span class=\"quote-raw\">$0</span>") : html;

    [GeneratedRegex(@"(?<=\n)&gt;(?: |(?=\n)|$)")]
    private static partial Regex QuoteMark();

    private static string Encode(string text, HtmlEncoder encoder) =>
        encoder.Encode(text).Replace("&#xA;", "\n").Replace("&#x3000;", "　");
}
