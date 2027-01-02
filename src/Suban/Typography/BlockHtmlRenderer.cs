using System.Text;
using System.Text.Encodings.Web;
using System.Text.Unicode;

namespace Suban;

/// <summary>
/// 素版单篇无状态渲染结果（纯 C# 生成，不依赖 Razor/MVC，与 <c>_Blocks.cshtml</c> 共用同一套排版与偏移规则）。
/// </summary>
public sealed record RenderedSubanFragment(
    string Title,
    ReadingProfile Profile,
    string Lang,
    string BodyClass,
    string Html,
    int PlainChars,
    bool HasMath,
    IReadOnlyList<FootnoteItem> Footnotes,
    IReadOnlyList<string> Features);

/// <summary>
/// 将素版 Markdown 或 <see cref="Volume"/> 直接渲染为标准素版 HTML 片段。
/// 供无需 ASP.NET Core MVC/Razor 或启用 NativeAOT 的桌面/本地宿主（如 Longe 拾页笔记）复用唯一排版真相源。
/// </summary>
public static class SubanFragmentRenderer
{
    private static readonly HtmlEncoder Encoder = HtmlEncoder.Create(UnicodeRanges.All);

    /// <summary>
    /// 从素版 Markdown 文本直接解析、按需转换简繁并渲染为素版 HTML 片段。
    /// </summary>
    public static RenderedSubanFragment RenderMarkdown(
        string title,
        string markdown,
        ReadingProfile profile = ReadingProfile.Auto,
        string lang = Script.Hans,
        ScriptTables? scripts = null,
        bool enableFootnotes = true,
        bool enableRuby = true,
        string inlineNoteLabel = "原书夹注")
    {
        var book = ParseBook(title, markdown, profile, lang, scripts, enableFootnotes, enableRuby);
        return RenderVolume(book, book.Volumes[0], inlineNoteLabel);
    }

    /// <summary>把单篇 Markdown 排成只有一卷的书，供片段渲染与阅读页视图的一致性核对共用。</summary>
    internal static Book ParseBook(
        string title,
        string markdown,
        ReadingProfile profile,
        string lang,
        ScriptTables? scripts = null,
        bool enableFootnotes = true,
        bool enableRuby = true)
    {
        var safeTitle = string.IsNullOrWhiteSpace(title) ? TextFormat.WholeBook : title.Trim();
        var normalized = WithVolumeHeader(safeTitle, markdown);
        var volume = TextFormat.ReadVolume("note.md", normalized, notesInline: false);
        var effectiveProfile = profile == ReadingProfile.Auto ? InferProfile(volume.Blocks) : profile;

        var book = new Book(
            Id: "note",
            Subject: effectiveProfile == ReadingProfile.Novel ? "小说" : "笔记",
            Title: safeTitle,
            By: "",
            Phrase: "",
            About: "",
            Source: "")
        {
            Era = effectiveProfile is ReadingProfile.ModernProse ? "现代" : "当代",
            Original = Script.Hans,
            Profile = effectiveProfile,
            EnableTextbookFootnotes = enableFootnotes,
            EnableRuby = enableRuby,
            Cover = Covers.ForWork("note", safeTitle, "song"),
            Volumes = [volume],
        };

        var targetLang = lang == Script.Hant ? Script.Hant : Script.Hans;
        return book.In(targetLang, scripts ?? ScriptTables.LoadDefault());
    }

    /// <summary>将已解析的 <see cref="Book"/> 与 <see cref="Volume"/> 渲染为素版 HTML 片段。</summary>
    public static RenderedSubanFragment RenderVolume(
        Book book,
        Volume volume,
        string inlineNoteLabel = "原书夹注")
    {
        ArgumentNullException.ThrowIfNull(book);
        ArgumentNullException.ThrowIfNull(volume);

        var profile = book.EffectiveProfile;
        var isModern = profile == ReadingProfile.ModernProse;
        var isNovel = profile == ReadingProfile.Novel;
        var allowRuby = book.UsesRuby;
        var noteLabel = string.IsNullOrWhiteSpace(inlineNoteLabel) ? "原书夹注" : inlineNoteLabel.Trim();

        var fnResult = TextbookFootnotes.Extract(book, volume);
        var footnoteMap = fnResult.Footnotes.Count == 0
            ? null
            : fnResult.Footnotes.ToDictionary(f => f.Id, StringComparer.Ordinal);
        var spansByAt = fnResult.SpansByBlockAt;
        var attachedByAt = fnResult.AttachedByAt;
        var standaloneByAt = fnResult.StandaloneByAt;
        var absorbedSet = fnResult.AbsorbedBlockAts;
        var sectionByHeadingAt = fnResult.Sections.ToDictionary(s => s.HeadingAt);

        IReadOnlyList<TextSpan> SpansFor(int blockAt) =>
            blockAt >= 0 && spansByAt.TryGetValue(blockAt, out var list) ? list : [];

        string RenderPart(string text, int blockAt, int offset, bool allowInlineNotes, bool last, bool allowMath, ref int inlineSeq)
        {
            var spans = SpansFor(blockAt);
            if ((!last || offset > 0) && spans.Count > 0)
                spans = InlineHtmlRenderer.Slice(spans, offset, text.EnumerateRunes().Count(), last);
            return InlineHtmlRenderer.Render(
                text, spans, Encoder, ref inlineSeq,
                allowInlineNotes: !isModern && allowInlineNotes,
                allowMath: isModern && allowMath,
                footnotes: footnoteMap,
                allowRuby: allowRuby,
                inlineNoteLabel: noteLabel);
        }

        string RenderAttached(int blockAt)
        {
            if (blockAt < 0 || footnoteMap is null || !attachedByAt.TryGetValue(blockAt, out var ids) || ids.Count == 0)
                return "";
            var sb = new StringBuilder();
            foreach (var id in ids)
            {
                if (!footnoteMap.TryGetValue(id, out var fn)) continue;
                sb.Append("<span class=\"fnref fnref-attached\" data-fnid=\"").Append(Encoder.Encode(fn.Id))
                  .Append("\" data-fnlayer=\"").Append(Encoder.Encode(fn.Layer))
                  .Append("\" data-tone=\"").Append(Encoder.Encode(fn.Tone))
                  .Append("\" data-ui=\"1\"><button type=\"button\" class=\"fnref-pin fnref-pill\" data-ui=\"1\" data-mark=\"")
                  .Append(Encoder.Encode(fn.DisplayMark))
                  .Append("\" aria-expanded=\"false\" aria-label=\"")
                  .Append(Encoder.Encode($"查看{fn.Label}")).Append("\"></button></span>");
            }
            return sb.ToString();
        }

        var blocks = volume.Blocks;
        var band = new TextbookBand(blocks);
        FootnoteSection? activeFnSection = null;
        var inlineSeq = 0;
        var sb = new StringBuilder(Math.Max(512, blocks.Count * 128));
        var features = new HashSet<string>(StringComparer.Ordinal);
        var hasMath = false;
        var plainChars = 0;

        for (var bi = 0; bi < blocks.Count; bi++)
        {
            var block = blocks[bi];
            plainChars += TextFormat.PlainText(block).EnumerateRunes().Count();
            if (!hasMath && BlockHasMath(block)) hasMath = true;

            FootnoteSection? startingFnSection = activeFnSection is null
                && block is Heading fhc
                && sectionByHeadingAt.TryGetValue(fhc.At, out var sec)
                ? sec : null;
            var rubric = isModern && activeFnSection is null && startingFnSection is null && block is Heading rh
                ? ReaderView.ClassifyModernRubric(rh) : null;
            var absorbed = activeFnSection is null && startingFnSection is null && absorbedSet.Contains(block.At);

            if (band.EndsBefore(bi, startsAnother: rubric is not null || startingFnSection is not null, absorbed))
            {
                sb.Append("</section>");
                band.Close();
            }
            if (block is Divider) continue;

            if (rubric is not null && block is Heading rbh)
            {
                band.Open(rbh, rubric);
                features.Add("五色栏目带");
                sb.Append("<section class=\"tb-band tb-").Append(Encoder.Encode(rubric.Kind)).Append("\">");
            }
            else
            {
                band.Pass(bi, absorbed);
            }

            if (startingFnSection is not null)
            {
                activeFnSection = startingFnSection;
                features.Add("弹出式注释");
                sb.Append("<div class=\"fn-section\" data-fn-section=\"1\" data-fn-count=\"")
                  .Append(startingFnSection.Count)
                  .Append("\"><button type=\"button\" class=\"fn-section-toggle\" data-ui=\"1\" aria-expanded=\"false\" data-label=\"")
                  .Append(Encoder.Encode(startingFnSection.SummaryLabel))
                  .Append("\"></button><div class=\"fn-section-body\">");
            }

            var inFnSection = activeFnSection is not null;
            var isAbsorbedDef = !inFnSection && absorbedSet.Contains(block.At);
            string? defLayer = isAbsorbedDef
                ? fnResult.Footnotes.FirstOrDefault(f => f.SourceBlockAt == block.At)?.Layer
                : null;
            FootnoteItem? standaloneFn = isAbsorbedDef
                && standaloneByAt.TryGetValue(block.At, out var sfnId)
                && footnoteMap is not null
                && footnoteMap.TryGetValue(sfnId, out var sfnItem)
                ? sfnItem : null;

            if (standaloneFn is not null)
            {
                features.Add("旁注");
                sb.Append("<div class=\"fn-standalone-wrap\" data-fnlayer=\"").Append(Encoder.Encode(standaloneFn.Layer)).Append("\">")
                  .Append("<span class=\"fnref fnref-standalone\" data-fnid=\"").Append(Encoder.Encode(standaloneFn.Id))
                  .Append("\" data-fnlayer=\"").Append(Encoder.Encode(standaloneFn.Layer))
                  .Append("\" data-tone=\"").Append(Encoder.Encode(standaloneFn.Tone))
                  .Append("\" data-ui=\"1\"><button type=\"button\" class=\"fnref-pin fnref-pill\" data-ui=\"1\" data-mark=\"")
                  .Append(Encoder.Encode(standaloneFn.DisplayMark))
                  .Append("\" aria-expanded=\"false\" aria-label=\"")
                  .Append(Encoder.Encode($"查看{standaloneFn.Label}")).Append("\"></button></span>");
            }

            switch (block)
            {
                case Heading h:
                    features.Add("层级标题");
                    RenderHeading(sb, h, rubric, RenderAttached(h.At), RenderPart, ref inlineSeq);
                    break;

                case Verse v when isModern:
                    features.Add("引诗精排");
                    AppendP(sb, isAbsorbedDef ? "poem-modern fn-def-block" : "poem-modern", v.At, defLayer, null,
                        InlineHtmlRenderer.HideQuoteMarks(RenderPart(v.Text, v.At, 0, false, true, true, ref inlineSeq)) + RenderAttached(v.At));
                    break;

                case Verse v when isNovel:
                    features.Add("嵌诗精排");
                    AppendP(sb, isAbsorbedDef ? "poem fn-def-block" : "poem", v.At, defLayer, null,
                        InlineHtmlRenderer.HideQuoteMarks(RenderPart(v.Text, v.At, 0, !inFnSection && !isAbsorbedDef, true, true, ref inlineSeq)) + RenderAttached(v.At));
                    break;

                case Verse v:
                    features.Add("朱笔圈点");
                    var vHtml = InlineHtmlRenderer.HideQuoteMarks(InlineHtmlRenderer.RenderVerse(
                        v.Text, SpansFor(v.At), Encoder, ref inlineSeq,
                        allowInlineNotes: !inFnSection && !isAbsorbedDef,
                        footnotes: footnoteMap, allowRuby: allowRuby, inlineNoteLabel: noteLabel));
                    AppendP(sb, isAbsorbedDef ? "verse fn-def-block" : "verse", v.At, defLayer, null, vHtml + RenderAttached(v.At));
                    break;

                case Note { Label: "" } n:
                    features.Add("古注批校");
                    var emptyKey = string.IsNullOrEmpty(n.AuthorKey) ? "inline_note" : n.AuthorKey;
                    var emptyTone = Annotations.ToneOf(emptyKey);
                    var emptyCls = isAbsorbedDef ? $"{NoteClass("", emptyKey)} fn-def-block" : NoteClass("", emptyKey);
                    AppendNoteP(sb, emptyCls, n.At, inFnSection || isAbsorbedDef ? null : emptyKey, defLayer, emptyTone,
                        RenderPart(n.Text, n.At, 0, false, true, true, ref inlineSeq) + RenderAttached(n.At));
                    break;

                case Note n:
                    features.Add("古注批校");
                    var key = string.IsNullOrEmpty(n.AuthorKey) ? Annotations.AuthorKeyOf(n.Label) : n.AuthorKey;
                    var tone = Annotations.ToneOf(key);
                    var labelLen = n.Label.EnumerateRunes().Count();
                    var noteCls = isAbsorbedDef ? $"{NoteClass(n.Label, key)} fn-def-block" : NoteClass(n.Label, key);
                    var content = "<b>" + RenderPart(n.Label, n.At, 0, false, n.Text.Length == 0, true, ref inlineSeq) + "</b>"
                        + RenderPart(n.Text, n.At, labelLen, !inFnSection && !isAbsorbedDef, true, true, ref inlineSeq)
                        + RenderAttached(n.At);
                    AppendNoteP(sb, noteCls, n.At, inFnSection || isAbsorbedDef ? null : key, defLayer, tone, content);
                    break;

                case Paragraph p when isModern:
                    if (MathSyntax.IsDisplayBlock(p.Text))
                    {
                        features.Add("数学公式");
                        AppendP(sb, "math-block", p.At, null, null,
                            RenderPart(p.Text, p.At, 0, false, true, true, ref inlineSeq) + RenderAttached(p.At));
                    }
                    else
                    {
                        var mp = band.Paragraph(bi);
                        var defClass = isAbsorbedDef ? "fn-def-block" : null;
                        if (band.Kind == "vocab" && mp.Kind is "plain" or "entry" && ReaderView.SplitVocabWords(p.Text) is { } words)
                        {
                            var vcls = defClass is null ? "vocab-list" : $"vocab-list {defClass}";
                            AppendP(sb, vcls, p.At, defLayer, null, RenderVocab(words, p.At, RenderPart, ref inlineSeq) + RenderAttached(p.At));
                        }
                        else
                        {
                            var (kindClass, leadTag, leadClass) = ModernStyle(mp.Kind);
                            if (mp.Kind == "quote-cite") features.Add("右对齐出处");
                            if (mp.Kind == "tb-alert") features.Add("提醒条");
                            var cls = kindClass is null ? defClass : defClass is null ? kindClass : $"{kindClass} {defClass}";
                            var pLang = mp.Kind is "foreign" or "dialogue" or "q-item" or "choice" or "b-item"
                                ? ForeignText.LangOf(p.Text) : null;
                            if (mp.Lead.Length == 0)
                            {
                                AppendP(sb, cls, p.At, defLayer, pLang,
                                    RenderPart(p.Text, p.At, 0, true, true, true, ref inlineSeq) + RenderAttached(p.At));
                            }
                            else
                            {
                                var inner = $"<{leadTag} class=\"{leadClass}\">"
                                    + RenderPart(mp.Lead, p.At, 0, true, mp.Rest.Length == 0, true, ref inlineSeq)
                                    + $"</{leadTag}>"
                                    + RenderPart(mp.Rest, p.At, mp.LeadRunes, true, true, true, ref inlineSeq)
                                    + RenderAttached(p.At);
                                AppendP(sb, cls, p.At, defLayer, pLang, inner);
                            }
                        }
                    }
                    break;

                case Paragraph p when isNovel:
                    var nextIsVerse = bi + 1 < blocks.Count && blocks[bi + 1] is Verse;
                    var novelKind = ReaderView.ClassifyNovelParagraph(p.Text, nextIsVerse);
                    var nKindCls = novelKind == "plain" ? null : novelKind;
                    var nDefCls = isAbsorbedDef ? "fn-def-block" : null;
                    var nCls = nKindCls is null ? nDefCls : nDefCls is null ? nKindCls : $"{nKindCls} {nDefCls}";
                    AppendP(sb, nCls, p.At, defLayer, null,
                        RenderPart(p.Text, p.At, 0, !inFnSection && !isAbsorbedDef, true, true, ref inlineSeq) + RenderAttached(p.At));
                    break;

                case Paragraph p:
                    AppendP(sb, isAbsorbedDef ? "fn-def-block" : null, p.At, defLayer, null,
                        RenderPart(p.Text, p.At, 0, !inFnSection && !isAbsorbedDef, true, true, ref inlineSeq) + RenderAttached(p.At));
                    break;

                case Gloss g:
                    features.Add("白话释义");
                    sb.Append("<details class=\"gloss\" open><summary lang=\"zh-Hans\"><span class=\"fold-label\">白话释义</span></summary><div class=\"gloss-body\">");
                    foreach (var gp in g.Paragraphs)
                        sb.Append("<p>").Append(EnrichmentMarkdown.RenderGlossInline(gp, Encoder)).Append("</p>");
                    if (g.Meta is { Length: > 0 } glossMeta)
                        sb.Append("<details class=\"origin\" lang=\"zh-Hans\"><summary>").Append(Encoder.Encode(g.OriginLabel))
                          .Append("</summary><p>").Append(Encoder.Encode(glossMeta)).Append("</p></details>");
                    sb.Append("</div></details>");
                    break;

                case Stanza st:
                    features.Add("诗节精排");
                    sb.Append("<div class=\"").Append(isAbsorbedDef ? "stanza fn-def-block" : "stanza").Append('"');
                    if (st.At >= 0) sb.Append(" data-at=\"").Append(st.At).Append('"');
                    if (defLayer is not null) sb.Append(" data-fnlayer=\"").Append(Encoder.Encode(defLayer)).Append('"');
                    sb.Append('>').Append(RenderStanza(st, SpansFor(st.At), footnoteMap, allowRuby, noteLabel, RenderAttached(st.At), ref inlineSeq)).Append("</div>");
                    break;

                case DramaCue dc:
                    features.Add("戏曲科介");
                    AppendP(sb, isAbsorbedDef ? "drama-cue fn-def-block" : "drama-cue", dc.At, defLayer, null,
                        RenderPart(dc.Text, dc.At, 0, false, true, true, ref inlineSeq) + RenderAttached(dc.At));
                    break;

                case DramaLine dl:
                    features.Add("戏曲唱白");
                    var dCls = "drama-line" + (dl.IsVerse ? " is-verse" : "") + (isAbsorbedDef ? " fn-def-block" : "");
                    AppendP(sb, dCls, dl.At, defLayer, null,
                        RenderDramaLine(dl, inFnSection || isAbsorbedDef, RenderPart, ref inlineSeq) + RenderAttached(dl.At));
                    break;

                case Table t:
                    features.Add("表格");
                    RenderTable(sb, t, SpansFor(t.At), isModern, inFnSection, isAbsorbedDef, footnoteMap, allowRuby, noteLabel, ref inlineSeq);
                    break;

                case Elision { MissingPage: int page }:
                    var missingText = book.Lang == Script.Hant ? $"〔底本缺第 {page} 頁〕" : $"〔底本缺第 {page} 页〕";
                    sb.Append("<p class=\"elision missing-leaf\" role=\"note\">").Append(Encoder.Encode(missingText)).Append("</p>");
                    break;

                case Elision:
                    sb.Append("<p class=\"elision\" title=\"此处有删节\">……</p>");
                    break;

                case Case c:
                    features.Add("四柱排盘");
                    sb.Append("<figure class=\"case\"");
                    if (c.At >= 0) sb.Append(" data-case-at=\"").Append(c.At).Append('"');
                    sb.Append("><div class=\"pillars\">");
                    foreach (var pillar in c.Pillars)
                        sb.Append("<span class=\"pillar\">").Append(Encoder.Encode(pillar)).Append("</span>");
                    sb.Append("</div>");
                    if (c.Luck.Count > 0)
                    {
                        sb.Append("<div class=\"luck\">");
                        foreach (var l in c.Luck)
                            sb.Append("<span>").Append(Encoder.Encode(l)).Append("</span>");
                        sb.Append("</div>");
                    }
                    sb.Append("</figure>");
                    break;

                case Illustration il:
                    features.Add("插图");
                    RenderIllustration(sb, il);
                    break;

                // 古注组、图解和宿主扩展块要靠阅读页的视图与脚本才能排；宁可报错，也不能悄悄少一块。
                default:
                    throw new NotSupportedException($"素版片段渲染器不支持 {block.GetType().Name} 块，请改用阅读页视图 Suban/_Blocks。");
            }

            if (standaloneFn is not null)
                sb.Append("</div>");

            if (activeFnSection is not null && (block.At == activeFnSection.LastBlockAt || bi == blocks.Count - 1))
            {
                sb.Append("</div></div>");
                activeFnSection = null;
            }

            if (band.Kind is not null && bi == blocks.Count - 1)
                sb.Append("</section>");
        }

        var html = sb.ToString();
        if (html.Contains("class=\"inote\"", StringComparison.Ordinal)) features.Add("双行/圆点夹注");
        if (html.Contains("<ruby>", StringComparison.Ordinal)) features.Add("生僻字注音");
        if (hasMath) features.Add("数学公式");

        var bodyClass = profile switch
        {
            ReadingProfile.ModernProse => "text modern",
            ReadingProfile.Novel => "text novel",
            ReadingProfile.Poetry => "text poetry",
            ReadingProfile.Drama => "text drama",
            ReadingProfile.Multilingual => "text multilingual",
            _ => "text classical",
        };

        return new RenderedSubanFragment(
            Title: book.Title,
            Profile: profile,
            Lang: book.Lang,
            BodyClass: bodyClass,
            Html: html,
            PlainChars: plainChars,
            HasMath: hasMath,
            Footnotes: fnResult.Footnotes,
            Features: [.. features]);
    }

    private delegate string PartRenderer(string text, int blockAt, int offset, bool allowInlineNotes, bool last, bool allowMath, ref int inlineSeq);

    /// <summary>
    /// 补上解析器要求的卷首行。正文自带的首行「# 标题」与篇名相同时由页面标题承担；
    /// 不同则作为正文标题保留，不能随卷首行一起丢掉。
    /// </summary>
    private static string WithVolumeHeader(string title, string markdown)
    {
        const string header = "# 笔记\n\n";
        var body = (markdown ?? "").ReplaceLineEndings("\n").Trim();
        if (!body.StartsWith("# ", StringComparison.Ordinal))
            return header + body;
        var end = body.IndexOf('\n');
        var heading = (end < 0 ? body : body[..end])[2..].Trim();
        var rest = end < 0 ? "" : body[(end + 1)..];
        return heading == title || heading.Length == 0
            ? header + rest
            : $"{header}## {heading}\n\n{rest}";
    }

    private static ReadingProfile InferProfile(IReadOnlyList<Block> blocks)
    {
        if (blocks.Count == 0) return ReadingProfile.ModernProse;
        var hasDrama = blocks.Any(b => b is DramaCue or DramaLine);
        if (hasDrama) return ReadingProfile.Drama;
        var stanzaCount = blocks.Count(b => b is Stanza);
        var proseCount = blocks.Count(b => b is Paragraph);
        if (stanzaCount > 0 && stanzaCount >= proseCount) return ReadingProfile.Poetry;
        var hasClassicalNote = blocks.Any(b => b is Note n && (n.Label.StartsWith("原注", StringComparison.Ordinal) || n.Label.StartsWith("原註", StringComparison.Ordinal) || n.AuthorKey != "aside"));
        var hasModernRubric = blocks.OfType<Heading>().Any(h => ReaderView.ClassifyModernRubric(h) is not null || ReaderView.SplitHeadingNumber(h.Text) is not null);
        if (hasClassicalNote && !hasModernRubric) return ReadingProfile.Classical;
        return ReadingProfile.ModernProse;
    }

    private static void RenderHeading(StringBuilder sb, Heading h, TextbookRubric? rubric, string attHtml, PartRenderer renderPart, ref int inlineSeq)
    {
        var tag = h.Level == 2 ? "h2" : h.Level == 3 ? "h3" : "h4";
        var nh = ReaderView.SplitHeadingNumber(h.Text);
        if (rubric is { Tag.Length: > 0 })
        {
            var titleOff = rubric.Tag.EnumerateRunes().Count() + rubric.Separator.EnumerateRunes().Count();
            sb.Append('<').Append(tag).Append(" id=\"").Append(Encoder.Encode(h.Id)).Append("\" class=\"tb-head\">")
              .Append("<span class=\"tb-tag\">").Append(renderPart(rubric.Tag, h.At, 0, false, false, true, ref inlineSeq)).Append("</span>")
              .Append("<span class=\"sec-sep\">").Append(Encoder.Encode(rubric.Separator)).Append("</span>")
              .Append("<span class=\"tb-title\">").Append(renderPart(rubric.Title, h.At, titleOff, false, true, true, ref inlineSeq)).Append(attHtml).Append("</span>")
              .Append("</").Append(tag).Append('>');
        }
        else if (rubric is not null)
        {
            sb.Append('<').Append(tag).Append(" id=\"").Append(Encoder.Encode(h.Id)).Append("\" class=\"tb-head tb-head-plain\">")
              .Append(renderPart(h.Text, h.At, 0, false, true, true, ref inlineSeq)).Append(attHtml)
              .Append("</").Append(tag).Append('>');
        }
        else if (nh is not null)
        {
            var titleOff = nh.Number.EnumerateRunes().Count() + nh.Separator.EnumerateRunes().Count();
            var sepHtml = nh.Separator.Contains('\u3000')
                ? $"<span class=\"sec-sep\">{Encoder.Encode(nh.Separator)}</span>"
                : Encoder.Encode(nh.Separator);
            sb.Append('<').Append(tag).Append(" id=\"").Append(Encoder.Encode(h.Id)).Append("\" class=\"sec-num\">")
              .Append("<span class=\"sec-no\">").Append(Encoder.Encode(nh.Number)).Append("</span>")
              .Append(sepHtml)
              .Append("<span class=\"sec-title\">").Append(renderPart(nh.Title, h.At, titleOff, false, true, true, ref inlineSeq)).Append(attHtml).Append("</span>")
              .Append("</").Append(tag).Append('>');
        }
        else
        {
            sb.Append('<').Append(tag).Append(" id=\"").Append(Encoder.Encode(h.Id)).Append("\">")
              .Append(renderPart(h.Text, h.At, 0, false, true, true, ref inlineSeq)).Append(attHtml)
              .Append("</").Append(tag).Append('>');
        }
    }

    private static string RenderStanza(
        Stanza st,
        IReadOnlyList<TextSpan> blockSpans,
        IReadOnlyDictionary<string, FootnoteItem>? footnoteMap,
        bool allowRuby,
        string inlineNoteLabel,
        string attachedHtml,
        ref int inlineSeq)
    {
        var sb = new StringBuilder();
        var offset = 0;
        void Line(string cls, string line, bool last, ref int seq)
        {
            var length = line.EnumerateRunes().Count();
            var spans = InlineHtmlRenderer.Slice(blockSpans, offset, length, last, separatorAfter: !last);
            sb.Append("<span class=\"").Append(cls).Append("\">")
              .Append(InlineHtmlRenderer.Render(line, spans, Encoder, ref seq, allowInlineNotes: false, allowMath: false, footnotes: footnoteMap, allowRuby: allowRuby, inlineNoteLabel: inlineNoteLabel));
            if (last) sb.Append(attachedHtml);
            sb.Append("</span>");
            if (!last) sb.Append('\n');
            offset += length + 1;
        }
        if (st.Label is { Length: > 0 } label) Line("stanza-label", label, last: st.Lines.Count == 0, ref inlineSeq);
        for (var i = 0; i < st.Lines.Count; i++) Line("stanza-line", st.Lines[i], last: i == st.Lines.Count - 1, ref inlineSeq);
        return sb.ToString();
    }

    private static string RenderDramaLine(DramaLine line, bool suppressSpeaker, PartRenderer renderPart, ref int inlineSeq)
    {
        if (line.Aria is { Length: > 0 } aria)
            return $"<span class=\"drama-aria\">{renderPart(aria + " ", line.At, 0, false, false, false, ref inlineSeq)}</span>"
                + InlineHtmlRenderer.HideQuoteMarks(renderPart(line.Text, line.At, aria.EnumerateRunes().Count() + 1, false, true, false, ref inlineSeq));
        if (!suppressSpeaker && TextFormat.SplitSpeaker(line.Text) is { } speaker && !(line.IsVerse && speaker.EndsWith('　')))
            return $"<strong class=\"drama-speaker\">{renderPart(speaker, line.At, 0, false, false, true, ref inlineSeq)}</strong>"
                + renderPart(line.Text[speaker.Length..], line.At, speaker.EnumerateRunes().Count(), false, true, true, ref inlineSeq);
        return InlineHtmlRenderer.HideQuoteMarks(renderPart(line.Text, line.At, 0, false, true, true, ref inlineSeq));
    }

    private static string RenderVocab(IReadOnlyList<(string Word, string Gap)> words, int blockAt, PartRenderer renderPart, ref int inlineSeq)
    {
        var sb = new StringBuilder();
        var offset = 0;
        for (var i = 0; i < words.Count; i++)
        {
            var end = i == words.Count - 1;
            var w = words[i].Word;
            if (w.Length > 0)
            {
                sb.Append("<span class=\"vocab-word\">")
                  .Append(renderPart(w, blockAt, offset, true, end && words[i].Gap.Length == 0, true, ref inlineSeq))
                  .Append("</span>");
                offset += w.EnumerateRunes().Count();
            }
            var g = words[i].Gap;
            if (g.Length > 0)
            {
                sb.Append("<span class=\"vocab-gap\">")
                  .Append(renderPart(g, blockAt, offset, true, end, true, ref inlineSeq))
                  .Append("</span>");
                offset += g.EnumerateRunes().Count();
            }
        }
        return sb.ToString();
    }

    private static void RenderTable(
        StringBuilder sb,
        Table t,
        IReadOnlyList<TextSpan> tableSpans,
        bool isModern,
        bool inFnSection,
        bool isAbsorbedDef,
        IReadOnlyDictionary<string, FootnoteItem>? footnoteMap,
        bool allowRuby,
        string inlineNoteLabel,
        ref int inlineSeq)
    {
        var offset = 0;
        var pair = t.Rows.Count > 0 && t.Rows.All(r => r.Length == 2);
        sb.Append(pair ? "<table class=\"pair\">" : "<table>");
        foreach (var row in t.Rows)
        {
            sb.Append("<tr>");
            foreach (var cell in row)
            {
                var length = cell.EnumerateRunes().Count();
                var spans = InlineHtmlRenderer.Slice(tableSpans, offset, length, last: false, separatorAfter: true);
                sb.Append("<td");
                if (isModern && ReaderView.IsCompactCell(cell)) sb.Append(" class=\"compact\"");
                if (t.At >= 0) sb.Append(" data-at=\"").Append(t.At + offset).Append('"');
                sb.Append('>')
                  .Append(InlineHtmlRenderer.Render(cell, spans, Encoder, ref inlineSeq,
                      allowInlineNotes: !isModern && !inFnSection && !isAbsorbedDef,
                      allowMath: isModern, footnotes: footnoteMap, allowRuby: allowRuby, inlineNoteLabel: inlineNoteLabel))
                  .Append("</td>");
                offset += length + 1;
            }
            sb.Append("</tr>");
        }
        sb.Append("</table>");
    }

    private static void RenderIllustration(StringBuilder sb, Illustration il)
    {
        sb.Append("<figure class=\"suban-figure\"><img src=\"").Append(Encoder.Encode(il.Src))
          .Append("\" alt=\"").Append(Encoder.Encode(il.Alt)).Append('"');
        if (il.Width is { } width) sb.Append(" width=\"").Append(width).Append('"');
        if (il.Height is { } height) sb.Append(" height=\"").Append(height).Append('"');
        sb.Append(" loading=\"lazy\" decoding=\"async\" />");
        var hasCaption = !string.IsNullOrWhiteSpace(il.Caption);
        var hasSource = !string.IsNullOrWhiteSpace(il.SourceNote);
        if (hasCaption || hasSource)
        {
            sb.Append("<figcaption>");
            if (hasCaption) sb.Append("<span>").Append(Encoder.Encode(il.Caption!)).Append("</span>");
            if (hasSource) sb.Append("<span class=\"suban-figure-src\">").Append(Encoder.Encode(il.SourceNote!)).Append("</span>");
            sb.Append("</figcaption>");
        }
        sb.Append("</figure>");
    }

    private static void AppendP(StringBuilder sb, string? cls, int at, string? fnLayer, string? lang, string innerHtml)
    {
        sb.Append("<p");
        if (!string.IsNullOrEmpty(cls)) sb.Append(" class=\"").Append(Encoder.Encode(cls)).Append('"');
        if (!string.IsNullOrEmpty(lang)) sb.Append(" lang=\"").Append(Encoder.Encode(lang)).Append('"');
        if (at >= 0) sb.Append(" data-at=\"").Append(at).Append('"');
        if (!string.IsNullOrEmpty(fnLayer)) sb.Append(" data-fnlayer=\"").Append(Encoder.Encode(fnLayer)).Append('"');
        sb.Append('>').Append(innerHtml).Append("</p>");
    }

    private static void AppendNoteP(StringBuilder sb, string cls, int at, string? author, string? fnLayer, string tone, string innerHtml)
    {
        sb.Append("<p class=\"").Append(Encoder.Encode(cls)).Append('"');
        if (at >= 0) sb.Append(" data-at=\"").Append(at).Append('"');
        if (!string.IsNullOrEmpty(author)) sb.Append(" data-author=\"").Append(Encoder.Encode(author)).Append('"');
        if (!string.IsNullOrEmpty(fnLayer)) sb.Append(" data-fnlayer=\"").Append(Encoder.Encode(fnLayer)).Append('"');
        if (!string.IsNullOrEmpty(tone)) sb.Append(" data-tone=\"").Append(Encoder.Encode(tone)).Append('"');
        sb.Append('>').Append(innerHtml).Append("</p>");
    }

    private static string NoteClass(string label, string authorKey) =>
        authorKey == "aside" ? "note comment aside-note"
        : label.StartsWith("原注", StringComparison.Ordinal) || label.StartsWith("原註", StringComparison.Ordinal) ? "note"
        : label.StartsWith("任氏", StringComparison.Ordinal) ? "note-body"
        : "note comment";

    private static (string? Class, string LeadTag, string LeadClass) ModernStyle(string kind) => kind switch
    {
        "plain" => (null, "", ""),
        "item-titled" => ("item item-titled", "strong", "lead"),
        "item" => (kind, "span", "item-no"),
        "b-item" => (kind, "span", "b-mark"),
        "choice" => (kind, "span", "choice-no"),
        "q-item" => (kind, "span", "q-no"),
        "tb-alert" => (kind, "strong", "alert-lead"),
        "tb-subhead" => (kind, "strong", "subhead-lead"),
        "dialogue" => (kind, "strong", "speaker"),
        "step" => (kind, "strong", "step-lead"),
        _ => (kind, "strong", "lead"),
    };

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
}
