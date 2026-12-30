using System.Text.RegularExpressions;

namespace Suban;

public sealed record TocItem(string Title, string Url, bool Current, IReadOnlyList<Heading> Children);

/// <summary>目录里挨着的、上一级题目相同的几目收成一组；没有上一级的自成一组，Name 是 null。</summary>
public sealed record TocGroup(string? Name, IReadOnlyList<TocItem> Items);

/// <summary>书页完整版目录按上一级题目分组（使用「・」分隔）；未分组的自成一组，Name 是 null。</summary>
public sealed record VolumeGroup(string? Name, IReadOnlyList<Volume> Volumes);

/// <summary>现代排本正文的语义段落分类（零字位偏移：Lead + Rest 逐字等于原文）。</summary>
public sealed record ModernParagraph(string Kind, string Lead, int LeadRunes, string Rest);

/// <summary>现代教材特色栏目分类（零字位偏移：Tag + Separator + Title 逐字等于原题）。</summary>
public sealed record TextbookRubric(string Kind, string Tag, string Separator, string Title);

/// <summary>多级数字编号标题拆分（如 2·1·1、2.1.1.3、1-2-3），保持 Number + Separator + Title 逐字等于原文。</summary>
public sealed record NumberedHeading(string Number, string Separator, string Title);

/// <summary>古典章回小说回目拆分（如「第一回　宴桃園豪傑三結義　斬黃巾英雄首立功」），保持逐字无损。</summary>
public sealed record NovelHeading(string Number, string FirstLine, string? SecondLine);

/// <summary>阅读页要显示的内容。节选版的一目和完整版的一卷用同一个版式。</summary>
public sealed partial record ReaderView(
    Book Book, Volume Volume, bool InExcerpt, string Title, string Where, string FullUrl,
    IReadOnlyList<Block> Blocks, IReadOnlyList<TocItem> Toc, string? VariantsFrom, string? Variants,
    VolumeAnnotations PageAnnotations, ReaderMeta Meta)
{
    /// <summary>在全书的什么位置，写给书架。</summary>
    public string Place => Toc.Count == 1 ? "" : $"{(InExcerpt ? "节选" : "完整版")} {Toc.Index().First(x => x.Item.Current).Index + 1} / {Toc.Count}";

    public TocItem? Previous => Neighbour(-1);
    public TocItem? Next => Neighbour(1);
    public bool HasGloss => Blocks.OfType<Gloss>().Any();
    public bool HasCommentary => Blocks.OfType<CommentaryGroup>().Any();
    public bool HasParallel => Meta.Parallel is { Tracks.Count: > 0 };
    public bool HasFiguresOrCases => Blocks.Any(b => b is Figure or Case || (b is CustomBlock cb && cb.AssetTags.Contains("figures")));
    public bool HasMeridian => Blocks.OfType<CustomBlock>().Any(cb => cb.AssetTags.Contains("meridian"));
    public bool HasMath =>
        MathSyntax.HasMath(Title)
        || Toc.Any(t => MathSyntax.HasMath(t.Title) || t.Children.Any(h => MathSyntax.HasMath(h.Text)))
        || Blocks.Any(BlockHasMath);
    public bool HasGroupedVolumes => Book.Volumes.Any(v => Split(v.Title).Parent is not null);
    public ReadingProfile Profile => Book.EffectiveProfile;
    public bool IsModern => Profile == ReadingProfile.ModernProse;
    public bool IsNovel => Profile == ReadingProfile.Novel;
    public bool IsPoetry => Profile == ReadingProfile.Poetry;
    public bool IsDrama => Profile == ReadingProfile.Drama;
    public bool IsMultilingual => Profile == ReadingProfile.Multilingual;

    private static bool BlockHasMath(Block b) => b switch
    {
        Heading h => MathSyntax.HasMath(h.Text),
        Paragraph p => MathSyntax.HasMath(p.Text),
        Verse v => MathSyntax.HasMath(v.Text),
        Note n => MathSyntax.HasMath(n.Label) || MathSyntax.HasMath(n.Text),
        Table t => t.Rows.Any(r => r.Any(MathSyntax.HasMath)),
        Gloss g => g.Paragraphs.Any(MathSyntax.HasMath),
        Stanza st => (st.Label is not null && MathSyntax.HasMath(st.Label)) || st.Lines.Any(MathSyntax.HasMath),
        DramaCue dc => MathSyntax.HasMath(dc.Text),
        DramaLine dl => (dl.Aria is not null && MathSyntax.HasMath(dl.Aria)) || MathSyntax.HasMath(dl.Text),
        CustomBlock cb => cb.HasMath,
        _ => false,
    };

    public IReadOnlyList<TextSpan> SpansFor(int blockAt) =>
        blockAt >= 0 && PageAnnotations.SpansByBlockAt.TryGetValue(blockAt, out var list) ? list : [];

    public IReadOnlyList<string> CaseVariantsFor(int blockAt) =>
        blockAt >= 0 && PageAnnotations.CaseVariantIdsByAt.TryGetValue(blockAt, out var list) ? list : [];

    private IReadOnlyDictionary<string, FootnoteItem>? _footnoteMap;
    public IReadOnlyDictionary<string, FootnoteItem>? FootnoteMap =>
        PageAnnotations.FootnoteList.Count == 0
            ? null
            : _footnoteMap ??= PageAnnotations.FootnoteList.ToDictionary(f => f.Id, StringComparer.Ordinal);

    public IReadOnlyList<FootnoteItem> AttachedFootnotesFor(int blockAt)
    {
        if (blockAt < 0 || !PageAnnotations.AttachedMap.TryGetValue(blockAt, out var ids) || FootnoteMap is null)
            return [];
        var list = new List<FootnoteItem>(ids.Count);
        foreach (var id in ids)
            if (FootnoteMap.TryGetValue(id, out var item)) list.Add(item);
        return list;
    }

    public FootnoteItem? StandaloneFootnoteFor(int blockAt) =>
        blockAt >= 0 && PageAnnotations.StandaloneMap.TryGetValue(blockAt, out var id) && FootnoteMap is not null
        && FootnoteMap.TryGetValue(id, out var item)
            ? item
            : null;

    public bool IsAbsorbedFootnoteBlock(int blockAt) =>
        blockAt >= 0 && PageAnnotations.AbsorbedSet.Contains(blockAt);

    public string? AbsorbedFootnoteLayer(int blockAt)
    {
        if (blockAt < 0 || !PageAnnotations.AbsorbedSet.Contains(blockAt)) return null;
        return PageAnnotations.FootnoteList.FirstOrDefault(f => f.SourceBlockAt == blockAt)?.Layer;
    }

    public FootnoteSection? FootnoteSectionAt(int headingAt) =>
        headingAt >= 0 ? PageAnnotations.SectionList.FirstOrDefault(s => s.HeadingAt == headingAt) : null;

    public IEnumerable<TocGroup> Groups
    {
        get
        {
            for (var i = 0; i < Toc.Count;)
            {
                var name = Split(Toc[i].Title).Parent;
                var n = name is null ? 1 : Toc.Skip(i).TakeWhile(x => Split(x.Title).Parent == name).Count();
                yield return new(name, [.. Toc.Skip(i).Take(n)]);
                i += n;
            }
        }
    }

    /// <summary>「明數・論五行及生成數」分成上一级的「明數」和本目的「論五行及生成數」。</summary>
    public static (string? Parent, string Name) Split(string title) =>
        title.Split('・', 2) is [var parent, var name] ? (parent, name) : (null, title);

    /// <summary>识别形如 2·1·1 / 2.1.1.3 / 1-2-3 的多级数字编号标题，供教材与现代著作通用排布。</summary>
    public static NumberedHeading? SplitHeadingNumber(string text)
    {
        var m = NumberedHeadingPattern().Match(text);
        return m.Success ? new(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value) : null;
    }

    /// <summary>识别形如「第一回　宴桃園豪傑三結義　斬黃巾英雄首立功」的章回小说对偶回目。</summary>
    public static NovelHeading? SplitNovelHeading(string text)
    {
        var m = NovelHeadingPattern().Match(text);
        if (!m.Success) return null;
        var second = m.Groups[3].Success ? m.Groups[3].Value : null;
        return new(m.Groups[1].Value, m.Groups[2].Value, second);
    }

    /// <summary>识别章回小说中的诗引短段与回末收束段（零字位偏移，不增删字符）。</summary>
    public static string ClassifyNovelParagraph(string text, bool nextIsVerse)
    {
        if (nextIsVerse && text.Length <= 24 && NovelPoemLead().IsMatch(text))
            return "poem-lead";
        if (text.Length <= 36 && NovelChapterEnd().IsMatch(text))
            return "chapter-end";
        return "plain";
    }

    /// <summary>把完整版各卷按上一级题目分组，供书页清晰展示两级目录。</summary>
    public static IReadOnlyList<VolumeGroup> GroupVolumes(IReadOnlyList<Volume> volumes)
    {
        var result = new List<VolumeGroup>();
        for (var i = 0; i < volumes.Count;)
        {
            var name = Split(volumes[i].Title).Parent;
            var n = name is null ? 1 : volumes.Skip(i).TakeWhile(v => Split(v.Title).Parent == name).Count();
            result.Add(new(name, [.. volumes.Skip(i).Take(n)]));
            i += n;
        }
        return result;
    }

    private static readonly string[] ProseIntroSuffixes =
    [
        "指出：", "说：", "說：", "云：", "雲：", "曰：", "有：", "如下：", "以下：", "包括：",
        "方面：", "三点：", "三點：", "几种：", "幾種：", "特点是：", "特點是：", "次序是：",
        "下页：", "下頁：", "如次：", "如下表：", "于下：", "於下：", "于后：", "於後：", "为：", "為：", "是：",
    ];

    private static readonly string[] ProseIntroContains =
    [
        "虽然", "雖然", "由于", "由於", "综上所述", "綜上所述", "但是", "一般", "所以", "因此", "故",
    ];

    /// <summary>识别现代教材中的特色栏目（实验/探究、思考与讨论、方法导引、资料卡片/科学史话、练习与应用），保持 Tag + Separator + Title 逐字无损。</summary>
    public static TextbookRubric? ClassifyModernRubric(Heading h)
    {
        var text = h.Text;
        if (string.IsNullOrEmpty(text)) return null;

        if (h.Level == 2 && ModernExerciseHeading().IsMatch(text))
            return new("exercise", "", "", text);

        if (h.Level == 2)
        {
            var endCard = ModernEndCardHeading().Match(text);
            if (endCard.Success) return MakeRubric("card", endCard, text);
            return null;
        }

        if (h.Level < 3) return null;

        var m = ModernLabHeading().Match(text);
        if (m.Success) return MakeRubric("lab", m, text);

        m = ModernThinkHeading().Match(text);
        if (m.Success) return MakeRubric("think", m, text);

        m = ModernMethodHeading().Match(text);
        if (m.Success) return MakeRubric("method", m, text);

        m = ModernCardHeading().Match(text);
        if (m.Success) return MakeRubric("card", m, text);

        return null;
    }

    private static TextbookRubric MakeRubric(string kind, Match m, string full)
    {
        if (m.Groups[2].Success && m.Groups[3].Success && m.Groups[3].Length > 0)
            return new(kind, m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value);
        return new(kind, "", "", full);
    }

    /// <summary>
    /// 按语义识别现代教材/专著段落（表题、表注、安全注意、实验步骤子标、图注、选择题选项、编号条目、词目领起段），不增删任何字符，
    /// 保证剥去 HTML 标签后与原文 Rune 偏移逐字一致。
    /// </summary>
    public static ModernParagraph ClassifyModernParagraph(string text, bool nextIsTable, bool prevIsTable)
    {
        if (nextIsTable && text.Length <= 45 && text.Contains('表') && !text.EndsWith('。'))
            return new("table-caption", "", 0, text);
        if (prevIsTable && text.StartsWith('※'))
            return new("table-note", "", 0, text);

        var alert = ModernAlertLead().Match(text);
        if (alert.Success)
        {
            var lead = alert.Groups[1].Value;
            return new("tb-alert", lead, lead.EnumerateRunes().Count(), alert.Groups[2].Value);
        }

        var subhead = ModernBracketSubhead().Match(text);
        if (subhead.Success)
        {
            var lead = subhead.Groups[1].Value;
            return new("tb-subhead", lead, lead.EnumerateRunes().Count(), subhead.Groups[2].Value);
        }

        if (!nextIsTable && text.Length <= 90 && ModernFigureCaption().IsMatch(text))
            return new("fig-caption", "", 0, text);

        if (!nextIsTable && text.Length <= 64 && ModernQuoteCite().IsMatch(text))
            return new("quote-cite", "", 0, text);

        var choice = ModernChoiceLead().Match(text);
        if (choice.Success)
        {
            var lead = choice.Groups[1].Value;
            return new("choice", lead, lead.EnumerateRunes().Count(), choice.Groups[2].Value);
        }

        var qItem = ModernQuestionLead().Match(text);
        if (qItem.Success)
        {
            var lead = qItem.Groups[1].Value;
            return new("q-item", lead, lead.EnumerateRunes().Count(), qItem.Groups[2].Value);
        }

        var item = ModernItemLead().Match(text);
        if (item.Success)
        {
            var no = item.Groups[1].Value;
            var rest = item.Groups[2].Value;
            var titled = ModernSpaceLead().Match(rest);
            if (titled.Success)
            {
                var lead = no + titled.Groups[1].Value;
                return new("item-titled", lead, lead.EnumerateRunes().Count(), titled.Groups[2].Value);
            }
            return new("item", no, no.EnumerateRunes().Count(), rest);
        }

        var spaceLead = ModernSpaceLead().Match(text);
        if (spaceLead.Success)
        {
            var lead = spaceLead.Groups[1].Value;
            return new("entry", lead, lead.EnumerateRunes().Count(), spaceLead.Groups[2].Value);
        }

        var colonLead = ModernColonLead().Match(text);
        if (colonLead.Success)
        {
            var lead = colonLead.Groups[1].Value;
            if (!ProseIntroSuffixes.Any(s => lead.EndsWith(s, StringComparison.Ordinal))
                && !ProseIntroContains.Any(w => lead.Contains(w, StringComparison.Ordinal)))
            {
                return new("entry", lead, lead.EnumerateRunes().Count(), colonLead.Groups[2].Value);
            }
        }

        return new("plain", "", 0, text);
    }

    private TocItem? Neighbour(int by) => Toc.ElementAtOrDefault(Toc.Index().First(x => x.Item.Current).Index + by);

    public static ReaderView? OfSection(Book book, int number, AnnotationIndex? annotations = null)
    {
        if (book.Excerpt.FirstOrDefault(s => s.Number == number) is not { } s) return null;
        var index = annotations ?? AnnotationIndex.Empty;
        var volAnn = index.ForVolume(book.Id, s.Volume.Slug);
        var pageAnn = SliceForExcerpt(s.Volume, s.Blocks, volAnn);
        var meta = BuildMeta(book, s.Volume, inExcerpt: true, s.Blocks, pageAnn, index);
        return new(book, s.Volume, true, s.Title, s.Volume.Title, $"{book.Url}/full/{s.Volume.Slug}{(s.Anchor is null ? "" : $"#{s.Anchor}")}", s.Blocks,
            [.. book.Excerpt.Select(x => new TocItem(x.Title, $"{book.Url}/{x.Number}", x == s, []))],
            s.VariantsFrom, s.Variants, pageAnn, meta);
    }

    public static ReaderView? OfVolume(Book book, string slug, AnnotationIndex? annotations = null)
    {
        if (book.Volumes.FirstOrDefault(v => v.Slug == slug) is not { } v) return null;
        var index = annotations ?? AnnotationIndex.Empty;
        var pageAnn = book.IsWork ? VolumeAnnotations.Empty : index.ForVolume(book.Id, v.Slug);
        var meta = BuildMeta(book, v, inExcerpt: false, v.Blocks, pageAnn, index);
        string VolumeUrl(string s) => book.IsWork ? $"{book.Url}/{s}" : $"{book.Url}/full/{s}";
        var url = VolumeUrl(v.Slug);
        return new(book, v, false, v.Title, "", url, v.Blocks,
            [.. book.Volumes.Select(x => new TocItem(x.Title, VolumeUrl(x.Slug), x == v, x == v ? [.. x.Headings.Where(h => h.Level <= 3)] : []))],
            null, null, pageAnn, meta);
    }

    private static VolumeAnnotations SliceForExcerpt(Volume volume, IReadOnlyList<Block> blocks, VolumeAnnotations volAnn)
    {
        if (volAnn.Variants.Count == 0 && volAnn.CrossRefs.Count == 0 && volAnn.FootnoteList.Count == 0)
            return VolumeAnnotations.Empty;

        var volPlaced = volume.Blocks.Where(b => b.At >= 0)
            .Select(b => (Block: b, End: b.At + Library.PlainText(b).EnumerateRunes().Count()))
            .ToArray();

        var spansByAt = new Dictionary<int, IReadOnlyList<TextSpan>>();
        var caseIdsByAt = new Dictionary<int, IReadOnlyList<string>>();
        var attachedByAt = new Dictionary<int, IReadOnlyList<string>>();
        var usedVariantIds = new HashSet<string>(StringComparer.Ordinal);
        var usedXrefIds = new HashSet<string>(StringComparer.Ordinal);
        var usedFootnoteIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var b in blocks)
        {
            if (b.At < 0) continue;
            var len = Library.PlainText(b).EnumerateRunes().Count();

            if (b is Case && volAnn.CaseVariantIdsByAt.TryGetValue(b.At, out var cIds))
            {
                caseIdsByAt[b.At] = cIds;
                foreach (var id in cIds) usedVariantIds.Add(id);
                continue;
            }

            if (volAnn.AttachedMap.TryGetValue(b.At, out var attIds))
            {
                attachedByAt[b.At] = attIds;
                foreach (var id in attIds) usedFootnoteIds.Add(id);
            }

            // 找到包含本节选段的完整卷原段，并平移子区间偏移
            var host = volPlaced.FirstOrDefault(x => x.Block.At <= b.At && x.End >= b.At + len);
            if (host.Block is null || !volAnn.SpansByBlockAt.TryGetValue(host.Block.At, out var hostSpans)) continue;
            var sliced = InlineHtmlRenderer.Slice(hostSpans, b.At - host.Block.At, len);
            if (sliced.Count == 0) continue;
            spansByAt[b.At] = sliced;
            foreach (var sp in sliced)
            {
                if (sp.Kind == InlineMarkKind.Variant) usedVariantIds.Add(sp.Id);
                else if (sp.Kind == InlineMarkKind.CrossRef) usedXrefIds.Add(sp.Id);
                else usedFootnoteIds.Add(sp.Id);
            }
        }

        var variants = volAnn.Variants.Where(v => usedVariantIds.Contains(v.Id)).ToList();
        var xrefs = volAnn.CrossRefs.Where(x => usedXrefIds.Contains(x.Id)).ToList();
        var footnotes = volAnn.FootnoteList.Where(f => usedFootnoteIds.Contains(f.Id)).ToList();
        return new VolumeAnnotations(spansByAt, caseIdsByAt, variants, xrefs,
            footnotes.Count > 0 ? footnotes : null,
            attachedByAt.Count > 0 ? attachedByAt : null);
    }

    private static ReaderMeta BuildMeta(
        Book book,
        Volume volume,
        bool inExcerpt,
        IReadOnlyList<Block> blocks,
        VolumeAnnotations ann,
        AnnotationIndex index)
    {
        var volumeSlug = volume.Slug;
        var layers = new List<LayerInfo>();

        var glossCount = blocks.OfType<Gloss>().Count();
        if (glossCount > 0)
            layers.Add(new LayerInfo("gloss", "白话", "zhu", glossCount, IsAuthor: false));

        var commentaryCount = blocks.OfType<CommentaryGroup>().Count();
        if (commentaryCount > 0)
            layers.Add(new LayerInfo("commentary", "历代古注", "dai", commentaryCount, IsAuthor: false));
        var plateCount = blocks.OfType<Illustration>().Count()
            + blocks.OfType<CustomBlock>().Count(c => c.LayerKey == "plate");
        if (plateCount > 0)
            layers.Add(new LayerInfo("plate", "插图", "zhu", plateCount, IsAuthor: false));
        foreach (var g in blocks.OfType<CustomBlock>().Where(c => c.LayerKey is not null and not "plate").GroupBy(c => c.LayerKey!, StringComparer.Ordinal))
        {
            var first = g.First();
            layers.Add(new LayerInfo(g.Key, first.LayerLabel ?? g.Key, first.LayerTone, g.Count(), IsAuthor: false));
        }

        var isModern = book.EffectiveProfile == ReadingProfile.ModernProse;
        var authorCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var authorOrder = new List<string>();
        var inlineNoteCount = 0;

        foreach (var b in blocks)
        {
            switch (b)
            {
                case Note n:
                    if (n.At >= 0 && ann.AbsorbedSet.Contains(n.At)) break;
                    var key = string.IsNullOrEmpty(n.AuthorKey) ? Annotations.AuthorKeyOf(n.Label) : n.AuthorKey;
                    if (string.IsNullOrEmpty(key)) key = "other";
                    if (!authorCounts.ContainsKey(key)) authorOrder.Add(key);
                    authorCounts[key] = authorCounts.GetValueOrDefault(key) + 1;
                    if (!isModern && key is not ("aside" or "inline_note")) inlineNoteCount += CountInlineParens(n.Text);
                    break;
                case Paragraph p:
                    if (!isModern) inlineNoteCount += CountInlineParens(p.Text);
                    break;
                case Verse v:
                    if (!isModern) inlineNoteCount += CountInlineParens(v.Text);
                    break;
                case Table t:
                    if (!isModern)
                        foreach (var row in t.Rows)
                            foreach (var cell in row)
                                inlineNoteCount += CountInlineParens(cell);
                    break;
            }
        }

        var fallbackIdx = 0;
        foreach (var key in authorOrder)
        {
            var tone = Annotations.ToneOf(key, fallbackIdx);
            if (!Annotations.HasFixedTone(key)) fallbackIdx++;
            layers.Add(new LayerInfo(key, index.AuthorLabel(key), tone, authorCounts[key], IsAuthor: true));
        }

        var fnList = ann.FootnoteList;
        var footnoteLayerCount = fnList.Count(f => f.Layer == "footnote");
        var marginItems = fnList.Where(f => f.Layer == "margin").ToList();
        if (footnoteLayerCount > 0)
            layers.Add(new LayerInfo("footnote", "课下注释", "zhe", footnoteLayerCount, IsAuthor: false));
        if (marginItems.Count > 0)
        {
            var marginLabel = marginItems.All(f => f.Kind == "tip") ? "学习提示"
                : marginItems.All(f => f.Kind == "margin") ? "教材旁注"
                : "旁注提示";
            layers.Add(new LayerInfo("margin", marginLabel, "dai", marginItems.Count, IsAuthor: false));
        }

        if (inlineNoteCount > 0)
            layers.Add(new LayerInfo("inote", "夹注", "zhe", inlineNoteCount, IsAuthor: false));
        if (ann.Variants.Count > 0)
            layers.Add(new LayerInfo("variant", "校记", "qing", ann.Variants.Count, IsAuthor: false));
        if (ann.CrossRefs.Count > 0)
            layers.Add(new LayerInfo("xref", "互引", "dai", ann.CrossRefs.Count, IsAuthor: false));

        var variantDtos = ann.Variants.Select(v => new VariantDto(
            v.Id, v.BlockAt, v.Anchored, v.Omission, v.Verdict, v.Kind,
            v.Base, v.Compare, v.Note, v.Evidence, v.Context)).ToList();
        var variantsUrl = !inExcerpt && ann.Variants.Count > 30
            ? $"/meta/{book.Lang}/{book.Id}/{volumeSlug}.json?v={ann.VariantsJson.Hash[..12]}"
            : null;

        var xrefDtos = ann.CrossRefs.Select(x => new CrossRefDto(
            x.Id, x.ToBook, x.Title, x.By, x.Era, x.Says, x.About, x.Phrase,
            x.CoverUrl, x.CoverPaper, x.CoverInk, x.TargetUrl, x.CountInVolume)).ToList();

        var footnoteDtos = fnList.Count > 0
            ? fnList.Select(f => new FootnoteDto(
                f.Id, f.Kind, f.Layer, f.Tone, f.Marker, f.DisplayMark,
                f.Label, f.Badge, f.Lemma, f.Body, f.SourceBlockAt)).ToList()
            : null;

        var parallel = book.IsWork ? null : ParallelTracks.BuildPageMeta(book, volume, inExcerpt, blocks, ann);

        return new ReaderMeta(book.Id, volumeSlug, inExcerpt, layers, variantDtos, xrefDtos, ann.Variants.Count, variantsUrl, footnoteDtos, parallel);
    }

    private static int CountInlineParens(string text) =>
        text.Contains('（') ? InlineParenCount().Count(text) : 0;

    [GeneratedRegex("（[^（）]+）")]
    private static partial Regex InlineParenCount();

    [GeneratedRegex(@"^(\d+(?:[·.．\-]\d+)+)([\s　]+)(.+)$")]
    private static partial Regex NumberedHeadingPattern();

    [GeneratedRegex(@"^(（\d+）|[\u2460-\u2473\u3251-\u325F\u32B1-\u32BF]|(?:[1-9][0-9]?|[a-z])\.(?=[\u3400-\u9fff「『（]))(.+)$", RegexOptions.Singleline)]
    private static partial Regex ModernItemLead();

    [GeneratedRegex(@"^([^，。；！？（）“”《》\n]{1,18})(　.+)$", RegexOptions.Singleline)]
    private static partial Regex ModernSpaceLead();

    [GeneratedRegex(@"^([^。；！？（）“”《》\n]{1,24}：)(.+)$", RegexOptions.Singleline)]
    private static partial Regex ModernColonLead();

    [GeneratedRegex(@"^(第[零〇一二三四五六七八九十百千0-9]+回)[\s　]+([^\s　]+)(?:[\s　]+([^\s　]+))?$")]
    private static partial Regex NovelHeadingPattern();

    [GeneratedRegex(@"(?:(?:詞|词|詩|诗|歌|讚|赞|賦|赋|銘|铭|謠|谣|表|檄|詔|诏|書|书)[嘆歎叹讚赞詠咏吟題题弔吊云雲曰]{0,2}|正是)[：:]\s*$")]
    private static partial Regex NovelPoemLead();

    [GeneratedRegex(@"^(?:练习与应用|練習與應用|复习与提高|複習與提高|复习参考题|複習參考題|课后活动|課後活動|练习|練習|习题|習題)(?:$|[\s　0-9])")]
    private static partial Regex ModernExerciseHeading();

    [GeneratedRegex(@"^((?:知识拓展|知識拓展)(?:（\d+）)?)(?:([：:\s　]+)(.+))?$")]
    private static partial Regex ModernEndCardHeading();

    [GeneratedRegex(@"^(【?(?:实验活动\s*\d*|實驗活動\s*\d*|实验\s*[\d\-－]*|實驗\s*[\d\-－]*|探究)】?(?:（\d+）)?)(?:([：:\s　]+)(.+))?$")]
    private static partial Regex ModernLabHeading();

    [GeneratedRegex(@"^((?:思考与讨论|思考與討論|交流与讨论|交流與討論|问题探讨|問題探討|问题思考|問題思考|讨论|討論)(?:（\d+）)?)(?:([：:\s　]+)(.+))?$")]
    private static partial Regex ModernThinkHeading();

    [GeneratedRegex(@"^((?:方法导引|方法導引|科学方法|科學方法|材料研读|材料研讀)(?:（\d+）)?)(?:([：:\s　]+)(.+))?$")]
    private static partial Regex ModernMethodHeading();

    [GeneratedRegex(@"^((?:资料卡片|資料卡片|科学史话|科學史話|科学[·・.]技术[·・.]社会|科學[·・.]技術[·・.]社會|化学与职业|化學與職業|研究与实践|研究與實踐|信息搜索|科学视野|科學視野|阅读与思考|閱讀與思考|探究与发现|探究與發現|信息技术应用|信息技術應用|文献阅读|文獻閱讀|拓展视野|拓展視野|相关史事|相關史事|人物扫描|人物掃描|知识拓展|知識拓展|知识链接|知識鏈接|学史崇德|學史崇德|提示|数据|數據)(?:（\d+）)?)(?:([：:\s　]+)(.+))?$")]
    private static partial Regex ModernCardHeading();

    [GeneratedRegex(@"^((?:注意|安全提示|特别提示|特別提示)[：:])(.+)$", RegexOptions.Singleline)]
    private static partial Regex ModernAlertLead();

    [GeneratedRegex(@"^(【[^【】\n]{2,14}】)(.*)$", RegexOptions.Singleline)]
    private static partial Regex ModernBracketSubhead();

    [GeneratedRegex(@"^(?:图|圖)(?:\s*\d[\d.\-－—]*[　\s]+|　)[^。！？\n]+$")]
    private static partial Regex ModernFigureCaption();

    [GeneratedRegex(@"^——[^\s—].+$")]
    private static partial Regex ModernQuoteCite();

    [GeneratedRegex(@"^([A-F][.．、]\s+)(.+)$", RegexOptions.Singleline)]
    private static partial Regex ModernChoiceLead();

    [GeneratedRegex(@"^(\d{1,2}[.．]\s+)(.+)$", RegexOptions.Singleline)]
    private static partial Regex ModernQuestionLead();

    [GeneratedRegex(@"且[聽听看]下[文回]分解[。！!]?$")]
    private static partial Regex NovelChapterEnd();
}
