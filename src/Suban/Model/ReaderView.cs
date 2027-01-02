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
    public bool UsesRuby => Book.UsesRuby;
    public bool UsesTextbookFootnotes => Book.UsesTextbookFootnotes;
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
        "指出：", "问：", "問：", "答：", "道：", "说：", "說：", "云：", "雲：", "曰：", "有：", "如下：", "以下：", "包括：",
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

        if (h.Level is 2 or 3 or 4 && ModernExerciseHeading().IsMatch(text))
            return new("exercise", "", "", text);

        if (h.Level is 2 or 3 or 4)
        {
            var vocab = ModernVocabHeading().Match(text);
            if (vocab.Success && !IsEnglishTitle(vocab)) return MakeRubric("vocab", vocab, text);

            var ex = ModernExampleHeading().Match(text);
            if (ex.Success && !IsEnglishTitle(ex)) return MakeRubric("example", ex, text);
        }

        if (h.Level == 2)
        {
            var h2Lab = ModernH2LabHeading().Match(text);
            if (h2Lab.Success && !IsEnglishTitle(h2Lab)) return MakeRubric("lab", h2Lab, text);

            var h2Think = ModernH2ThinkHeading().Match(text);
            if (h2Think.Success && !IsEnglishTitle(h2Think)) return MakeRubric("think", h2Think, text);

            var h2Method = ModernH2MethodHeading().Match(text);
            if (h2Method.Success && !IsEnglishTitle(h2Method)) return MakeRubric("method", h2Method, text);

            var endCard = ModernEndCardHeading().Match(text);
            if (endCard.Success && !IsEnglishTitle(endCard)) return MakeRubric("card", endCard, text);
            return null;
        }

        if (h.Level < 3) return null;

        var m = ModernLabHeading().Match(text);
        if (m.Success && !IsEnglishTitle(m)) return MakeRubric("lab", m, text);

        m = ModernThinkHeading().Match(text);
        if (m.Success && !IsEnglishTitle(m)) return MakeRubric("think", m, text);

        m = ModernMethodHeading().Match(text);
        if (m.Success && !IsEnglishTitle(m)) return MakeRubric("method", m, text);

        m = ModernCardHeading().Match(text);
        if (m.Success && !IsEnglishTitle(m)) return MakeRubric("card", m, text);

        return null;
    }

    private static TextbookRubric MakeRubric(string kind, Match m, string full)
    {
        if (m.Groups[2].Success && m.Groups[3].Success && m.Groups[3].Length > 0)
            return new(kind, m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value);
        return new(kind, "", "", full);
    }

    /// <summary>「Vocabulary and grammar」「Culture shock」「Project management」是一整个英文题目，不是「栏目名 + 题目」；多词固定英文栏目名（题目首字母大写时）及带选学「*」前缀的栏目放行，「Using Language to learn」仍是一整个题目。</summary>
    private static bool IsEnglishTitle(Match m) =>
        m.Groups[3].Success && m.Groups[2].Value == " "
        && !(m.Groups[1].Value.Contains(' ') && char.IsAsciiLetterUpper(m.Groups[3].Value[0])) && !m.Groups[1].Value.StartsWith('*')
        && char.IsAsciiLetter(m.Groups[1].Value[^1]) && char.IsAsciiLetter(m.Groups[3].Value[0]);

    /// <summary>
    /// 按语义识别现代教材/专著段落（表题、表注、安全注意、实验步骤子标、图注、选择题选项、编号条目、项目符号条目、词目领起段），不增删任何字符，
    /// 保证剥去 HTML 标签后与原文 Rune 偏移逐字一致。
    /// </summary>
    public static ModernParagraph ClassifyModernParagraph(string text, bool nextIsTable, bool prevIsTable) =>
        ClassifyModernParagraph(text, nextIsTable, prevIsTable, inVocabBand: false);

    /// <summary>
    /// 按语义识别现代教材/专著段落；处于 <c>vocab</c> 栏目带内时支持无音标英文短语词条的悬挂排布，
    /// <paramref name="inHyphenTalk"/> 表示这一段「- 」夹在一问一答里（见 <see cref="IsHyphenTalk"/>），按对话而不是清单排。
    /// </summary>
    public static ModernParagraph ClassifyModernParagraph(string text, bool nextIsTable, bool prevIsTable, bool inVocabBand, bool inHyphenTalk = false)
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

        var step = ModernStepLead().Match(text);
        if (step.Success)
        {
            var lead = step.Groups[1].Value;
            return new("step", lead, lead.EnumerateRunes().Count(), step.Groups[2].Value);
        }

        var word = ModernWordEntry().Match(text);
        if (word.Success)
        {
            var lead = word.Groups[1].Value;
            return new("word", lead, lead.EnumerateRunes().Count(), word.Groups[2].Value);
        }

        if (inVocabBand)
        {
            var phrase = ModernVocabPhraseEntry().Match(text);
            if (phrase.Success && phrase.Groups[2].Value.Any(ForeignText.IsHan) && !LatinClause().IsMatch(phrase.Groups[2].Value))
            {
                var lead = phrase.Groups[1].Value;
                return new("word", lead, lead.EnumerateRunes().Count(), phrase.Groups[2].Value);
            }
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

        var taskItem = ModernTaskLead().Match(text);
        if (taskItem.Success)
        {
            var lead = taskItem.Groups[1].Value;
            return new("q-item", lead, lead.EnumerateRunes().Count(), taskItem.Groups[2].Value);
        }

        // 「1 Listen and read.」题号后面没有点。「10 Hz 的声音」「12 June」开头的数字是正文。
        var bare = ModernBareQuestionLead().Match(text);
        if (bare.Success && ForeignText.IsDominant(text))
        {
            var lead = bare.Groups[1].Value;
            return new("q-item", lead, lead.EnumerateRunes().Count(), bare.Groups[2].Value);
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

        if (DialogueLead(text, inHyphenTalk) is { } speaker)
            return new("dialogue", speaker, speaker.EnumerateRunes().Count(), text[speaker.Length..]);

        var bullet = ModernBulletLead().Match(text);
        if (bullet.Success && HasBulletBody(bullet.Groups[1].Value, bullet.Groups[2].Value))
        {
            var lead = bullet.Groups[1].Value;
            return new("b-item", lead, lead.EnumerateRunes().Count(), bullet.Groups[2].Value);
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
            // 冒号前带逗号的多半是一句完整的叙述（「一天早晨，他说：」），不是词目；几个短语并列的才是（「阳胜则热，阳胜则阴病：」）。
            if ((!lead.Contains('，') || IsParallelTerm(lead))
                && !ProseIntroSuffixes.Any(s => lead.EndsWith(s, StringComparison.Ordinal))
                && !ProseIntroContains.Any(w => lead.Contains(w, StringComparison.Ordinal)))
            {
                return new("entry", lead, lead.EnumerateRunes().Count(), colonLead.Groups[2].Value);
            }
        }

        if (ForeignText.IsDominant(text))
            return new("foreign", "", 0, text);

        return new("plain", "", 0, text);
    }

    /// <summary>逗号隔开的几个四到六字短语，前后至少重复两个字，是并列的一条词目。</summary>
    private static bool IsParallelTerm(string lead)
    {
        var parts = lead.TrimEnd().TrimEnd('：', ':').Split('，');
        return parts.All(p => p.Length is >= 4 and <= 6 && p.All(ForeignText.IsHan))
            && parts.Zip(parts.Skip(1)).All(p => p.First.Intersect(p.Second).Count() >= 2);
    }

    /// <summary>
    /// 外语对话的说话人（连同冒号）或破折号；不是对话则为 null。半角冒号后要有空格，
    /// 全角冒号后面必须真是外文，「A：表示面积」这样的符号说明不算。
    /// </summary>
    private static string? DialogueLead(string text, bool inHyphenTalk)
    {
        var dash = ModernDashDialogue().Match(text);
        if (dash.Success)
            return ForeignText.IsDominant(text) ? (dash.Groups[1].Success ? dash.Groups[1].Value : dash.Groups[3].Value) : null;
        if (inHyphenTalk && ModernHyphenLine().Match(text) is { Success: true } hyphen && ForeignText.IsDominant(text))
            return hyphen.Groups[1].Value;

        var m = ModernDialogueLead().Match(text);
        if (!m.Success)
        {
            m = ModernWideDialogueLead().Match(text);
            if (!m.Success || !SpeaksForeign(m.Groups[1].Value, m.Groups[2].Value)) return null;
        }
        var speaker = m.Groups[1].Value.TrimEnd().TrimEnd(':', '：').TrimEnd().Replace("\u0301", "");
        // 「Unit 3:」「Step 1:」去掉编号再比。
        var label = speaker.TrimEnd("0123456789".ToCharArray()).TrimEnd();
        return NonDialogueSpeakers.Contains(speaker) || NonDialogueSpeakers.Contains(label) ? null : m.Groups[1].Value;
    }

    /// <summary>
    /// 「- 」既列清单也写对话。连着的几段里有问有答（「- Where’s the playground?」「- It’s behind the hall.」），
    /// 或有一段拿 Yes / No 起头，才算对话；全是陈述句或全是问句的是清单。
    /// </summary>
    internal static bool IsHyphenTalk(IReadOnlyList<Block> blocks, int i)
    {
        if (!IsHyphenLine(i)) return false;
        var from = i;
        while (IsHyphenLine(from - 1)) from--;
        for (var k = from; IsHyphenLine(k); k++)
        {
            var text = ((Paragraph)blocks[k]).Text;
            if (HyphenReply().IsMatch(text)) return true;
            if (text.TrimEnd().EndsWith('?') && IsHyphenLine(k + 1) && !AsksFirst(((Paragraph)blocks[k + 1]).Text)) return true;
        }
        return false;

        // 答完再反问一句（「- I like pop. What about you?」）仍是回答，所以只看头一句。
        static bool AsksFirst(string text) => text.AsSpan().IndexOfAny(".!?…") is >= 0 and var end && text[end] == '?';
        bool IsHyphenLine(int k) => k >= 0 && k < blocks.Count && blocks[k] is Paragraph p && p.Text.StartsWith('-') && ModernHyphenLine().IsMatch(p.Text);
    }

    /// <summary>
    /// 符号后面确实有条目内容。竖式的「- 37」、填空的「□ + □ = □」「○ × 9」和单独一排圆点都不是清单。
    /// </summary>
    private static bool HasBulletBody(string lead, string body)
    {
        var mark = lead[0];
        if (lead.Length == 1) return TightBulletBody().IsMatch(body) && !(mark == '◎' && CircleName().IsMatch(body)) && !(mark == '·' && body.TrimEnd().EndsWith('·'));
        if (mark is not ('-' or '□' or '○'))
            return body.Any(c => char.IsLetterOrDigit(c) || c == '$');
        return !BlankOrOperator.Contains(body[0]) && InlineTex().Replace(body, "").Any(char.IsLetter);
    }

    private static readonly System.Buffers.SearchValues<char> BlankOrOperator = System.Buffers.SearchValues.Create("+＋-－−×÷*/=＝<>＜＞≈□○");

    [GeneratedRegex(@"\$[^$]*\$")]
    private static partial Regex InlineTex();

    // 符号紧贴正文时要像句子才算条目：「•103」「▸D」是页码和图上的字母，「••」是花边。
    [GeneratedRegex(@"^[.．]{0,2}[（(“‘「『《【_\p{L}\p{N}].*(?:[\p{IsCJKUnifiedIdeographs}\p{IsHiragana}\p{IsKatakana}]{2}|\p{L}{3})|^[\p{L}]{2}", RegexOptions.Singleline)]
    private static partial Regex TightBulletBody();

    // 「◎O的半径为4」里的 ◎ 是圆的记号。
    [GeneratedRegex(@"^[A-Z0](?![A-Za-z])")]
    private static partial Regex CircleName();

    /// <summary>冒号后头一个字母就是外文。「电压：U = IR」是公式，要像句子才算说话。</summary>
    private static bool SpeaksForeign(string speaker, string line)
    {
        foreach (var ch in line)
        {
            if (ForeignText.IsKana(ch) || ForeignText.IsCyrillic(ch)) return true;
            if (ForeignText.IsHan(ch)) return ForeignText.HasKana(line) && !ForeignText.HasChineseOnlyHan(line);
            if (ForeignText.IsLatin(ch))
                return ForeignText.IsLatin(speaker[0]) ? LatinWord().IsMatch(line) : ForeignText.IsDominant(line) && LatinPhrase().IsMatch(line);
        }
        return false;
    }

    [GeneratedRegex(@"\b(?:OK|I|[A-Z][a-z]+|[a-z]{2,})\b")]
    private static partial Regex LatinWord();

    [GeneratedRegex(@"\b[A-Za-z']+ [a-z']{2,}\b")]
    private static partial Regex LatinPhrase();

    private static readonly HashSet<string> NonDialogueSpeakers = new(StringComparer.OrdinalIgnoreCase)
    {
        "Note", "Notes", "Tip", "Tips", "Example", "Examples", "Language Goals", "Language Goal",
        "Grammar", "Grammar Focus", "Unit", "Module", "Topic", "Section", "Task", "Project",
        "Key", "Answer", "Answers", "http", "https",
        "Title", "Subject", "From", "To", "Date", "Time", "Place", "Name", "Age", "Address", "Tel", "Phone",
        "Email", "E-mail", "Price", "Survey", "Step",
        "Образец", "Пример", "Например", "Модель", "Задание",
        "例", "例句", "例词", "例詞", "例如", "注", "注意", "提示", "说明", "說明", "比较", "比較", "参考", "參考",
        "替换词", "替換詞", "生词", "生詞", "词汇", "詞彙", "译文", "譯文", "读音", "讀音", "发音", "發音", "句型", "语法", "語法",
    };

    /// <summary>
    /// 把「读读写写」一类的词表拆成「词 + 分隔」，逐字拼回就是原文。
    /// 只认三个以上、用空格或顿号隔开的短词，其余段落返回 null 照常排。
    /// </summary>
    public static IReadOnlyList<(string Word, string Gap)>? SplitVocabWords(string text)
    {
        var words = new List<(string Word, string Gap)>();
        var at = 0;
        while (at < text.Length)
        {
            var end = text.AsSpan(at).IndexOfAny(VocabGaps);
            end = end < 0 ? text.Length : at + end;
            var next = end;
            while (next < text.Length && VocabGaps.Contains(text[next])) next++;
            var word = text[at..end];
            var bare = VocabReading().Replace(word, "");
            if (bare.Length is 0 or > 8 || !bare.All(c => ForeignText.IsHan(c) || char.IsSurrogate(c) || c is >= '①' and <= '⑳')) return null;
            words.Add((word, text[end..next]));
            at = next;
        }
        return words.Count >= 3 ? words : null;
    }

    private static readonly System.Buffers.SearchValues<char> VocabGaps = System.Buffers.SearchValues.Create("　 、，\n\t。");

    private TocItem? Neighbour(int by) => Toc.ElementAtOrDefault(Toc.Index().First(x => x.Item.Current).Index + by);

    public static ReaderView? OfSection(Book book, int number, AnnotationIndex? annotations = null)
    {
        if (book.Excerpt.FirstOrDefault(s => s.Number == number) is not { } s) return null;
        var index = annotations ?? AnnotationIndex.Empty;
        var volAnn = book.IsWork ? VolumeAnnotations.Empty : index.ForVolume(book.Id, s.Volume.Slug);
        if ((annotations is null || ReferenceEquals(annotations, AnnotationIndex.Empty) || book.IsWork || !string.IsNullOrEmpty(book.Waiting)) && book.UsesTextbookFootnotes)
            volAnn = VolumeAnnotations.FromFootnotes(TextbookFootnotes.Extract(book, s.Volume));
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
        if ((annotations is null || ReferenceEquals(annotations, AnnotationIndex.Empty) || book.IsWork || !string.IsNullOrEmpty(book.Waiting)) && book.UsesTextbookFootnotes)
            pageAnn = VolumeAnnotations.FromFootnotes(TextbookFootnotes.Extract(book, v));
        var meta = BuildMeta(book, v, inExcerpt: false, v.Blocks, pageAnn, index);
        string VolumeUrl(string s) => book.IsWork ? $"{book.Url}/{s}" : $"{book.Url}/full/{s}";
        var url = VolumeUrl(v.Slug);
        return new(book, v, false, v.Title, "", url, v.Blocks,
            [.. book.Volumes.Select(x => new TocItem(x.Title, VolumeUrl(x.Slug), x == v, x == v ? [.. x.Headings.Where(h => h.Level <= 3)] : []))],
            null, null, pageAnn, meta);
    }

    private static VolumeAnnotations SliceForExcerpt(Volume volume, IReadOnlyList<Block> blocks, VolumeAnnotations volAnn)
    {
        if (volAnn.Variants.Count == 0 && volAnn.SpansByBlockAt.Count == 0 && volAnn.CrossRefs.Count == 0 && volAnn.FootnoteList.Count == 0)
            return VolumeAnnotations.Empty;

        var volPlaced = volume.Blocks.Where(b => b.At >= 0)
            .Select(b => (Block: b, End: b.At + Library.PlainText(b).EnumerateRunes().Count()))
            .ToArray();

        var spansByAt = new Dictionary<int, IReadOnlyList<TextSpan>>();
        var caseIdsByAt = new Dictionary<int, IReadOnlyList<string>>();
        var attachedByAt = new Dictionary<int, IReadOnlyList<string>>();
        var standaloneByAt = new Dictionary<int, string>();
        var fullBlockAts = new HashSet<int>();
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

            if (volAnn.StandaloneMap.TryGetValue(b.At, out var stId))
            {
                standaloneByAt[b.At] = stId;
                usedFootnoteIds.Add(stId);
            }

            // 找到包含本节选段的完整卷原段，并平移子区间偏移
            var host = volPlaced.FirstOrDefault(x => x.Block.At <= b.At && x.End >= b.At + len);
            if (host.Block is not null && host.Block.At == b.At && host.End == b.At + len)
                fullBlockAts.Add(b.At);
            if (host.Block is null || !volAnn.SpansByBlockAt.TryGetValue(host.Block.At, out var hostSpans)) continue;
            var sliced = InlineHtmlRenderer.Slice(hostSpans, b.At - host.Block.At, len);
            if (sliced.Count == 0) continue;
            spansByAt[b.At] = sliced;
            foreach (var sp in sliced)
            {
                if (sp.Kind == InlineMarkKind.Variant) usedVariantIds.Add(sp.Id);
                else if (sp.Kind == InlineMarkKind.CrossRef) usedXrefIds.Add(sp.Id);
                else if (sp.Kind == InlineMarkKind.Footnote) usedFootnoteIds.Add(sp.Id);
            }
        }

        var variants = volAnn.Variants.Where(v => usedVariantIds.Contains(v.Id)).ToList();
        var xrefs = volAnn.CrossRefs.Where(x => usedXrefIds.Contains(x.Id)).ToList();
        var footnotes = volAnn.FootnoteList.Where(f => usedFootnoteIds.Contains(f.Id)).ToList();
        var absorbedAts = new HashSet<int>();
        foreach (var stAt in standaloneByAt.Keys)
            if (fullBlockAts.Contains(stAt)) absorbedAts.Add(stAt);
        foreach (var fn in footnotes)
            if (fn.SourceBlockAt >= 0 && fullBlockAts.Contains(fn.SourceBlockAt) && volAnn.AbsorbedSet.Contains(fn.SourceBlockAt))
                absorbedAts.Add(fn.SourceBlockAt);
        var sections = new List<FootnoteSection>();
        foreach (var sec in volAnn.SectionList)
        {
            if (!fullBlockAts.Contains(sec.HeadingAt) || !fullBlockAts.Contains(sec.LastBlockAt)) continue;
            if (!footnotes.Any(f => f.SourceBlockAt >= sec.HeadingAt && f.SourceBlockAt <= sec.LastBlockAt)) continue;
            sections.Add(sec);
            foreach (var at in fullBlockAts)
                if (at >= sec.HeadingAt && at <= sec.LastBlockAt && volAnn.AbsorbedSet.Contains(at))
                    absorbedAts.Add(at);
        }
        return new VolumeAnnotations(spansByAt, caseIdsByAt, variants, xrefs,
            footnotes.Count > 0 ? footnotes : null,
            attachedByAt.Count > 0 ? attachedByAt : null,
            standaloneByAt.Count > 0 ? standaloneByAt : null,
            absorbedAts.Count > 0 ? absorbedAts : null,
            sections.Count > 0 ? sections : null);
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
        var allowRuby = book.UsesRuby;
        var authorCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var authorOrder = new List<string>();
        var inlineNoteCount = 0;

        IReadOnlyList<TextSpan> BlockSpans(int blockAt) =>
            blockAt >= 0 && ann.SpansByBlockAt.TryGetValue(blockAt, out var list) ? list : [];

        foreach (var b in blocks)
        {
            switch (b)
            {
                case Note n:
                    if (n.At >= 0 && ann.AbsorbedSet.Contains(n.At)) break;
                    var hasLabel = !string.IsNullOrEmpty(n.Label);
                    var key = !string.IsNullOrEmpty(n.AuthorKey) ? n.AuthorKey
                        : hasLabel ? Annotations.AuthorKeyOf(n.Label)
                        : "inline_note";
                    if (string.IsNullOrEmpty(key)) key = "other";
                    if (!authorCounts.ContainsKey(key)) authorOrder.Add(key);
                    authorCounts[key] = authorCounts.GetValueOrDefault(key) + 1;
                    if (!isModern && hasLabel && key is not ("aside" or "inline_note"))
                    {
                        var labelLen = n.Label.EnumerateRunes().Count();
                        var sub = labelLen > 0
                            ? InlineHtmlRenderer.Slice(BlockSpans(n.At), labelLen, n.Text.EnumerateRunes().Count())
                            : BlockSpans(n.At);
                        inlineNoteCount += CountInlineParens(n.Text, allowRuby, sub);
                    }
                    break;
                case Paragraph p:
                    if (!isModern && (p.At < 0 || !ann.AbsorbedSet.Contains(p.At)))
                        inlineNoteCount += CountInlineParens(p.Text, allowRuby, BlockSpans(p.At));
                    break;
                case Verse v:
                    if (!isModern && (v.At < 0 || !ann.AbsorbedSet.Contains(v.At)))
                        inlineNoteCount += CountInlineParens(v.Text, allowRuby, BlockSpans(v.At));
                    break;
                case Table t:
                    if (!isModern && (t.At < 0 || !ann.AbsorbedSet.Contains(t.At)))
                    {
                        var tableSpans = BlockSpans(t.At);
                        var offset = 0;
                        foreach (var row in t.Rows)
                            foreach (var cell in row)
                            {
                                var len = cell.EnumerateRunes().Count();
                                var sub = InlineHtmlRenderer.Slice(tableSpans, offset, len, last: false, separatorAfter: true);
                                inlineNoteCount += CountInlineParens(cell, allowRuby, sub);
                                offset += len + 1;
                            }
                    }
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
            layers.Add(new LayerInfo("footnote", isModern ? "课下注释" : "注释", "zhe", footnoteLayerCount, IsAuthor: false));
        if (marginItems.Count > 0)
        {
            var marginLabel = marginItems.All(f => f.Kind == "tip") ? "学习提示"
                : marginItems.All(f => f.Kind == "margin") ? (isModern ? "教材旁注" : "旁注")
                : "旁注提示";
            layers.Add(new LayerInfo("margin", marginLabel, "dai", marginItems.Count, IsAuthor: false));
        }

        if (inlineNoteCount > 0)
            layers.Add(new LayerInfo("inote", "夹注", "zhe", inlineNoteCount, IsAuthor: false));
        if (ann.Variants.Count > 0)
            layers.Add(new LayerInfo("variant", "校记", "qing", ann.Variants.Count, IsAuthor: false));
        if (ann.CrossRefs.Count > 0)
            layers.Add(new LayerInfo("xref", "互引", "dai", ann.CrossRefs.Count, IsAuthor: false));
        if (ann.SpansByBlockAt.Values.SelectMany(l => l).Where(s => s.Kind == InlineMarkKind.Link).ToList() is [var firstLink, ..] linkSpans)
            layers.Add(new LayerInfo("link", firstLink.SubKind ?? "链接", "zi", linkSpans.Count, IsAuthor: false));

        var variantDtos = ann.Variants.Select(v => new VariantDto(
            v.Id, v.BlockAt, v.Anchored, v.Omission, v.Verdict, v.Kind,
            v.Base, v.Compare, v.Note, v.Evidence, v.Context)).ToList();
#if !SUBAN_CORE
        var variantsUrl = !inExcerpt && ann.Variants.Count > 30
            ? $"/meta/{book.Lang}/{book.Id}/{volumeSlug}.json?v={ann.VariantsJson.Hash[..12]}"
            : null;
#else
        string? variantsUrl = null;
#endif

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

    private static int CountInlineParens(string text, bool allowRuby, IReadOnlyList<TextSpan> spans)
    {
        if (!text.Contains('（')) return 0;
        var rubies = allowRuby ? RubySyntax.FindSpans(text) : [];
        var hasSideFn = spans.Any(s => s.Kind == InlineMarkKind.Footnote && s.SubKind == "side" && s.End > s.Start);
        if (rubies.Count == 0 && !hasSideFn)
            return InlineParenCount().Count(text);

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
        int RuneAt(int pos) => offsets is null ? pos : Array.BinarySearch(offsets, pos);

        var count = 0;
        foreach (Match m in InlineParenCount().Matches(text))
        {
            var start = RuneAt(m.Index);
            var end = RuneAt(m.Index + m.Length);
            if (rubies.Any(r => start < r.End && end > r.Start)) continue;
            if (hasSideFn && spans.Any(s => s.Kind == InlineMarkKind.Footnote && s.SubKind == "side" && start < s.End && end > s.Start)) continue;
            count++;
        }
        return count;
    }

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

    [GeneratedRegex(@"^(?:练习与应用|練習與應用|复习与提高|[複復]習與提高|复习参考题|[複復]習參考題|复习巩固|[複復]習鞏固|综合运用|綜合運用|拓广探索|拓廣探索|课后活动|課後活動|探究与拓展|探究與拓展|单元学习任务|單元學習任務|单元研习任务|單元研習任務|单元测评|單元測評|思考探究|积累拓展|積累拓展|写作实践|寫作實踐|综合性学习|綜合性學習|随堂练习|隨堂練習|回顾与思考|回顧與思考|动手动脑学物理|動手動腦學物理|自我检测|自我檢測|思考与练习|思考與練習|自我评价|自我評價|自我测试|自我測試|拓展性课题|拓展性課題|(?:[一二三四五六七八九十]+、\s*)?(?:概念检测|概念檢測|拓展应用|拓展應用)|复习题|[複復]習題|本章小结|本章小結|单元小结|單元小結|小结|小結|练习|練習|习题|習題|Assessing Your Progress|Self Check|Review)(?:$|[\s　0-9\.：:（(①-⑳])")]
    private static partial Regex ModernExerciseHeading();

    [GeneratedRegex(@"^((?:读读写写|讀讀寫寫|生词表|生詞表|词汇表|詞[彙匯]表|Words and Expressions(?: in Each Unit)?|Vocabulary(?: Index)?|Word Bank)(?:（\d+）|[①-⑳])?)(?:([：:\s　]+)(.+))?$")]
    private static partial Regex ModernVocabHeading();

    [GeneratedRegex(@"^((?:例\s*\d+|例题(?:\s*\d+)?|例題(?:\s*\d+)?|Example\s*\d*))(?:([：:\s　]+)(.+))?$")]
    private static partial Regex ModernExampleHeading();

    [GeneratedRegex(@"^((?:实验活动\s*\d*|實驗活動\s*\d*|实验与探究|實驗與探究|实验探究|實驗探究|学生实验|學生實驗|演示实验|演示實驗|进一步探究|進一步探究|实验\s*[\d\-－]*|實驗\s*[\d\-－]*|演示|探究[·・.]实践|探究[·・.]實踐|探究|想想做做|做一做|数学活动|數學活動|综合探究|綜合探究|综合与实践|綜合與實踐|课外实践|課外實踐|课外探究|課外探究|课题研究|課題研究|到社会中去|到社會中去|学习活动|學習活動|(?:\*\s*)?Project|BEFORE YOU WATCH|Before You Watch|WHILE YOU WATCH|While You Watch|AFTER YOU WATCH|After You Watch)(?:（\d+）|[①-⑳])?)(?:([：:\s　]+)(.+))?$")]
    private static partial Regex ModernH2LabHeading();

    [GeneratedRegex(@"^((?:思考[·・.]讨论|思考[·・.]討論|思考与讨论|思考與討論|交流与讨论|交流與討論|交流讨论|交流討論|问题探讨|問題探討|问题思考|問題思考|想想议议|想想議議|想一想[，,、]?议一议|想一想[，,、]?議一議|思与学|思與學|思考点|思考點|思考|学思之窗|學思之窗|问题探究|問題探究|探究与分享|探究與分享|思维训练|思維訓練|批判性思维|批判性思維|拓展思考|REFLECTING)(?:（\d+）|[①-⑳])?)(?:([：:\s　]+)(.+))?$")]
    private static partial Regex ModernH2ThinkHeading();

    [GeneratedRegex(@"^((?:方法导引|方法導引|科学方法|科學方法|材料研读|材料研讀|学习聚焦|學習聚焦|本节聚焦|本節聚焦|技能训练|技能訓練|预习|預習|阅读提示|閱讀提示|阅读指导|閱讀指導|单元导语|單元導語|活动提示|活動提示|探究活动目标|探究活動目標|探究活动建议|探究活動建議|探究路径参考|探究路徑參考|学习目标|學習目標|本节目标|本節目標|通过本节学习[，,]你将知道|通過本節學習[，,]你將知道|Listening and Speaking|Reading and Thinking|Listening and Talking|Reading for Writing|Reading and Writing|Using Language|Discovering Useful Structures|Using Structures|Grammar Focus|Language Goals|语法聚焦|語法聚焦|语法与表达|語法與表達|交际与表达|交際與表達|Pronunciation|语音|語音)(?:（\d+）|[①-⑳])?)(?:([：:\s　]+)(.+))?$")]
    private static partial Regex ModernH2MethodHeading();

    [GeneratedRegex(@"^((?:资料卡片|資料卡片|生物科学史话|生物科學史話|科学史话|科學史話|生物科技进展|生物科技進展|与社会的联系|與社會的聯[繫系]|相关信息|相關信息|科学[·・.]技术[·・.]社会|科學[·・.]技術[·・.]社會|化学[·・.]技术[·・.]社会|化學[·・.]技術[·・.]社會|化学与职业|化學與職業|与生物学有关的职业|與生物學有關的職業|科学家的故事|科學家的故事|(?:\*\s*)?(?:科学漫步|科學漫步|拓展学习|拓展學習|文献阅读与数学写作|文獻閱讀與數學寫作|Video Time|Expanding Your World)|STSE|STS|文献阅读|文獻閱讀|理论评析|理論評析|学习资源|學習資源|知识拓展|知識拓展|阅读材料|閱讀材料|科学世界|科學世界|名著导读|名著導讀|写作指导|寫作指導|补白|補白|文化窗|Culture|学到了什么|學到了什麼|学完本课题你应该知道|學完本課題你應該知道|读一读|讀一讀|小资料|小資料|阅读与思考|閱讀與思考|信息技术应用|信息技術應用|作者简介|作者簡介|学习提示|學習提示|你知道吗|你知道嗎|课外阅读|課外閱讀|课外读|課外讀)(?:（\d+）|[①-⑳])?)(?:([：:\s　]+)(.+))?$")]
    private static partial Regex ModernEndCardHeading();

    [GeneratedRegex(@"^(【?(?:实验活动\s*\d*|實驗活動\s*\d*|学生实验|學生實驗|演示实验|演示實驗|实验探究|實驗探究|进一步探究|進一步探究|实验与探究|實驗與探究|实验\s*[\d\-－]*|實驗\s*[\d\-－]*|演示|探究[·・.]实践|探究[·・.]實踐|探究|想想做做|做一做|观察与思考|觀察與思考|资料分析|資料分析|数学活动|數學活動|综合与实践|綜合與實踐|综合探究|綜合探究|课外实践|課外實踐|课外探究|課外探究|课题研究|課題研究|到社会中去|到社會中去|学习活动|學習活動|活动|活動|DIY|(?:\*\s*)?Project|BEFORE YOU WATCH|Before You Watch|WHILE YOU WATCH|While You Watch|AFTER YOU WATCH|After You Watch)】?(?:（\d+）|[①-⑳])?)(?:([：:\s　]+)(.+))?$")]
    private static partial Regex ModernLabHeading();

    [GeneratedRegex(@"^((?:思考[·・.]讨论|思考[·・.]討論|思考与讨论|思考與討論|交流与讨论|交流與討論|交流讨论|交流討論|问题探讨|問題探討|问题思考|問題思考|想想议议|想想議議|想一想[，,、]?议一议|想一想[，,、]?議一議|想一想|议一议|議一議|观察与猜想|觀察與猜想|思与学|思與學|思考点|思考點|思考|学思之窗|學思之窗|问题探究|問題探究|探究与分享|探究與分享|思维训练|思維訓練|批判性思维|批判性思維|拓展思考|REFLECTING|观察|觀察|归纳|歸納|讨论|討論|问题|問題)(?:（\d+）|[①-⑳])?)(?:([：:\s　]+)(.+))?$")]
    private static partial Regex ModernThinkHeading();

    [GeneratedRegex(@"^((?:方法导引|方法導引|科学方法|科學方法|材料研读|材料研讀|学习聚焦|學習聚焦|本节聚焦|本節聚焦|技能训练|技能訓練|预习|預習|阅读提示|閱讀提示|阅读指导|閱讀指導|单元导语|單元導語|活动提示|活動提示|探究活动目标|探究活動目標|探究活动建议|探究活動建議|探究路径参考|探究路徑參考|学习目标|學習目標|本节目标|本節目標|通过本节学习[，,]你将知道|通過本節學習[，,]你將知道|Listening and Speaking|Reading and Thinking|Listening and Talking|Reading for Writing|Reading and Writing|Using Language|Discovering Useful Structures|Using Structures|Grammar Focus|Language Goals|语法聚焦|語法聚焦|语法与表达|語法與表達|交际与表达|交際與表達|Pronunciation|语音|語音)(?:（\d+）|[①-⑳])?)(?:([：:\s　]+)(.+))?$")]
    private static partial Regex ModernMethodHeading();

    [GeneratedRegex(@"^((?:资料卡片|資料卡片|生物科学史话|生物科學史話|科学史话|科學史話|生物科技进展|生物科技進展|与社会的联系|與社會的聯[繫系]|相关信息|相關信息|科学[·・.]技术[·・.]社会|科學[·・.]技術[·・.]社會|化学[·・.]技术[·・.]社会|化學[·・.]技術[·・.]社會|化学与职业|化學與職業|与生物学有关的职业|與生物學有關的職業|科学家的故事|科學家的故事|研究与实践|研究與實踐|信息搜索|科学视野|科學視野|科学世界|科學世界|(?:\*\s*)?(?:科学漫步|科學漫步|拓展学习|拓展學習|文献阅读与数学写作|文獻閱讀與數學寫作|Video Time|Expanding Your World)|STSE|STS|发展空间|發展空間|阅读材料|閱讀材料|阅读卡|閱讀卡|探究与发现|探究與發現|信息技术应用|信息技術應用|阅读与思考|閱讀與思考|你知道吗|你知道嗎|文献阅读|文獻閱讀|拓展视野|拓展視野|历史纵横|歷史縱橫|史料阅读|史料閱讀|学习拓展|學習拓展|学习资源|學習資源|相关史事|相關史事|人物扫描|人物掃描|知识拓展|知識拓展|知识链接|知識鏈接|学史崇德|學史崇德|学到了什么|學到了什麼|学完本课题你应该知道|學完本課題你應該知道|理论评析|理論評析|案例|自学窗|自學窗|阅读|閱讀|问题研究|問題研究|相关链接|相關鏈接|专家点评|專家點評|名词点击|名詞點擊|补白|補白|名著导读|名著導讀|写作指导|寫作指導|作者简介|作者簡介|小资料|小資料|课外阅读|課外閱讀|课外读|課外讀|读一读|讀一讀|文化窗|Culture|学习提示|學習提示|提示|数据|數據)(?:（\d+）|[①-⑳])?)(?:([：:\s　]+)(.+))?$")]
    private static partial Regex ModernCardHeading();

    [GeneratedRegex(@"^((?:注意|安全提示|特别提示|特別提示)[：:])(.+)$", RegexOptions.Singleline)]
    private static partial Regex ModernAlertLead();

    [GeneratedRegex(@"^(【[^【】\n]{2,14}】)(.*)$", RegexOptions.Singleline)]
    private static partial Regex ModernBracketSubhead();

    [GeneratedRegex(@"^(?:(?:图|圖)(?:\s*\d[\d.\-－—]*(?:[　\s]+[^\s。！？\n][^。！？\n]*)?|　[^\s。！？\n][^。！？\n]*)|▲[　\s]*[^\s。！？\n][^。！？\n]*)$")]
    private static partial Regex ModernFigureCaption();

    [GeneratedRegex(@"^——[^\s—].+$")]
    private static partial Regex ModernQuoteCite();

    // 「A、組織消費合作社」是文件里的分条，不是选项；顿号后面有空格才算。
    [GeneratedRegex(@"^([A-F](?:[.．、]\s+|[.．](?=[\u3400-\u9fff（“‘「『《【])))(\S.*)$", RegexOptions.Singleline)]
    private static partial Regex ModernChoiceLead();

    [GeneratedRegex(@"^(\d{1,2}[.．](?:\s+|(?=[\u3400-\u9fff（“‘「『《【])))(.+)$", RegexOptions.Singleline)]
    private static partial Regex ModernQuestionLead();

    // 课本里的「•」「◎」常常紧贴正文，照样是条目；短横和 □ ○ 后面没有空格时是减号或填空框，不算。
    [GeneratedRegex(@"^([·•●◎◆▪▸○□\-][　\s]+|[·•●◎◆▪▸])(.+)$", RegexOptions.Singleline)]
    private static partial Regex ModernBulletLead();

    [GeneratedRegex(@"^(\d{1,2}[a-f][　\s]+)(?=[A-Za-z\u3400-\u9fff「『（“""])(.+)$", RegexOptions.Singleline)]
    private static partial Regex ModernTaskLead();

    private const string LatinName = @"[A-Za-z\u00C0-\u024F\u0400-\u04FF][A-Za-z\u00C0-\u024F\u0400-\u04FF\u0301\u0300\u03080-9 .'’\-]{0,24}";

    [GeneratedRegex($@"^({LatinName}:\s+)(.+)$", RegexOptions.Singleline)]
    private static partial Regex ModernDialogueLead();

    [GeneratedRegex($@"^((?:{LatinName}|[^，。；！？（）“”《》\s：:]{{1,12}})[：:]\s*)(.+)$", RegexOptions.Singleline)]
    private static partial Regex ModernWideDialogueLead();

    // 「-COOH 基团」是化学式，「—Samuel Johnson」是引文署名，「- A boy meets a girl.」是普通清单项，都不是说话；
    // 半角短横「- 」紧跟引号才直接算说话，有问有答的另看 IsHyphenTalk，其余是项目符号 b-item。
    [GeneratedRegex(@"^(?:([—–－]\s*)(?=[A-ZА-ЯЁ])(.*[.!?…]['’""”»)]*\s*)|(-\s+)(?=[""“‘«][A-ZА-ЯЁ])(.*[.!?…][""”’»)]\s*))$", RegexOptions.Singleline)]
    private static partial Regex ModernDashDialogue();

    [GeneratedRegex(@"^(-\s+)(?=[A-ZА-ЯЁ])(.*[.!?…]['’""”»)]*\s*)$", RegexOptions.Singleline)]
    private static partial Regex ModernHyphenLine();

    // 一段里连写「- Can she swim? - No, she can’t.」，或者拿 Yes / No 起头。
    [GeneratedRegex(@"\?\s*-\s+[A-ZА-ЯЁ]|^-\s+(?:Yes|No|Да|Нет)[,.!]")]
    private static partial Regex HyphenReply();

    // 词条的释义里不会有整句英文；「Grammar 时间介词Complete the table with …」是小标题连着题目。
    [GeneratedRegex(@"[A-Za-z']{2,} [A-Za-z']+ [A-Za-z']{2,}")]
    private static partial Regex LatinClause();

    [GeneratedRegex(@"^(\d{1,2}[　\s]+)(?!(?:Jan|Feb|Mar|Apr|May|June?|July?|Aug|Sept?|Oct|Nov|Dec)[a-z]*\b)(?=[A-ZÀ-ÖА-ЯЁ])([^=＝→⇌]+)$", RegexOptions.Singleline)]
    private static partial Regex ModernBareQuestionLead();

    // 例题的推导步骤。「证明：」「解：」常单独占一行，后面可以没有字。
    [GeneratedRegex(@"^((?:解|证明|證明|证|證|分析|答|解答|(?:解|证|證)法[一二三四五1-9]?)[：:])(.*)$", RegexOptions.Singleline)]
    private static partial Regex ModernStepLead();

    // 外语单词表的一条：词　/音标/　释义（允许 * / △ / ▲ 非课标词前缀）。方括号还用来标文献号和「[sic]」，后面接着词性、汉字或到此为止才算音标。
    [GeneratedRegex(@"^((?:[\*△▲]\s*)?[A-Za-z\u00C0-\u024F][A-Za-z\u00C0-\u024F .'’()\-]{0,40}[　\s]+)((?:/[^/\[\]\u3400-\u9fff]{1,48}/|\[[^/\[\]\u3400-\u9fff0-9]{1,48}\](?=[　\s]*(?:$|[\u3400-\u9fff（(]|[a-z]{1,5}\.))).*)$", RegexOptions.Singleline)]
    private static partial Regex ModernWordEntry();

    // vocab 栏目带内无音标的英文短语/词条（如 at last　终于；最终、△leave ... alone　不打扰）
    [GeneratedRegex(@"^((?:[\*△▲]\s*)?[A-Za-z\u00C0-\u024F][A-Za-z\u00C0-\u024F .'’()\-/…]{0,56}?[　\s\t]+)((?:(?:n|v|vt|vi|adj|adv|prep|pron|conj|num|art|int|aux|det|phr|abbr)\.(?:\s*[&/]\s*[a-z]{1,4}\.)*[　\s]+)?[\u3400-\u9fff（「『“].*)$", RegexOptions.Singleline)]
    private static partial Regex ModernVocabPhraseEntry();

    [GeneratedRegex("（[^（）]{1,24}）")]
    private static partial Regex VocabReading();

    /// <summary>词汇表里不该折行的短格：音标、词性、页码。</summary>
    public static bool IsCompactCell(string cell) => cell.Length is > 0 and <= 32 && CompactCell().IsMatch(cell);

    [GeneratedRegex(@"^(?:[/\[][^/\[\]\u3400-\u9fff]+[/\]]|(?:n|v|vt|vi|adj|adv|prep|pron|conj|num|art|int|aux|det|phr)\.(?:\s*[&/]\s*[a-z]+\.)*|[pP]\.?\s?\d{1,3}|（?\d{1,3}）?)$")]
    private static partial Regex CompactCell();

    [GeneratedRegex(@"且[聽听看]下[文回]分解[。！!]?$")]
    private static partial Regex NovelChapterEnd();
}
