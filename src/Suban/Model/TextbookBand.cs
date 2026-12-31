namespace Suban;

/// <summary>
/// 现代教材栏目带（<c>&lt;section class="tb-band"&gt;</c>）从哪里开始、到哪里收住。
/// 视图逐块往下走，先问 <see cref="EndsBefore"/>，再 <see cref="Open"/> 或 <see cref="Pass"/>。
/// </summary>
internal sealed class TextbookBand(IReadOnlyList<Block> blocks)
{
    /// <summary>底本没有写「---」时，栏目在哪里自动收住。</summary>
    private enum Ending
    {
        /// <summary>到下一个同级或更高级标题。多段的「问题思考」「想想议议」都是这样。</summary>
        AtHeading,
        /// <summary>只含一段（「学习聚焦」「学习目标」）。</summary>
        AfterParagraph,
        /// <summary>题目列完，回到叙述就收（「思考与讨论」）。</summary>
        AfterQuestions,
        /// <summary>图注之后回到叙述就收（「实验 1-1」）。</summary>
        AfterFigure,
    }

    private readonly (ModernParagraph Value, bool InVocab)?[] _paragraphs = new (ModernParagraph, bool)?[blocks.Count];
    private int _level;
    private Ending _ending;
    private bool _bodyDone;
    private bool _sawFocusItems;

    /// <summary>正开着的栏目种类；没有则为 null。</summary>
    public string? Kind { get; private set; }

    /// <summary>第 <paramref name="i"/> 段的语义分类。一段会被问到几次，只算一遍。</summary>
    public ModernParagraph Paragraph(int i)
    {
        var inVocab = Kind == "vocab";
        if (_paragraphs[i] is { } cached && cached.InVocab == inVocab)
            return cached.Value;
        var value = ReaderView.ClassifyModernParagraph(
            ((Paragraph)blocks[i]).Text,
            nextIsTable: i + 1 < blocks.Count && blocks[i + 1] is Table,
            prevIsTable: i > 0 && blocks[i - 1] is Table,
            inVocabBand: inVocab,
            inHyphenTalk: ReaderView.IsHyphenTalk(blocks, i));
        _paragraphs[i] = (value, inVocab);
        return value;
    }

    public bool EndsBefore(int i, bool startsAnother, bool absorbed)
    {
        if (Kind is null) return false;
        if (startsAnother || blocks[i] is Divider) return true;
        if (blocks[i] is Heading h) return h.Level <= _level;
        if (!_bodyDone || absorbed || !IsProse(i)) return false;
        var kind = Paragraph(i).Kind;
        return _ending switch
        {
            Ending.AfterParagraph => kind is not ("b-item" or "item" or "item-titled" or "q-item")
                && !(_sawFocusItems && IsShortQuestion(((Paragraph)blocks[i]).Text)),
            Ending.AfterQuestions => kind is "plain" or "entry" or "fig-caption",
            Ending.AfterFigure => kind is "plain" or "entry",
            _ => false,
        };
    }

    public void Open(Heading heading, TextbookRubric rubric)
    {
        Kind = rubric.Kind;
        _level = heading.Level;
        _bodyDone = false;
        _sawFocusItems = false;
        _ending = rubric.Kind switch
        {
            "method" when Starts("学习聚焦", "學習聚焦", "学习目标", "學習目標", "本节聚焦", "本節聚焦") => Ending.AfterParagraph,
            "think" when Starts("思考与讨论", "思考與討論", "思考·讨论", "思考·討論", "思考・讨论", "思考・討論", "思考.讨论", "思考.討論") => Ending.AfterQuestions,
            "lab" when Starts("实验", "實驗") && !heading.Text.Contains("探究") && !Starts("实验活动", "實驗活動") => Ending.AfterFigure,
            _ => Ending.AtHeading,
        };

        bool Starts(params ReadOnlySpan<string> names)
        {
            foreach (var name in names)
                if (heading.Text.StartsWith(name, StringComparison.Ordinal)) return true;
            return false;
        }
    }

    /// <summary>栏目里排过一块，记下它的主体是不是已经排完。</summary>
    public void Pass(int i, bool absorbed)
    {
        if (Kind is null || absorbed) return;
        if (_ending == Ending.AfterParagraph && IsProse(i))
        {
            var text = ((Paragraph)blocks[i]).Text;
            var k = Paragraph(i).Kind;
            if (k is "b-item" or "item" or "item-titled" or "q-item"
                || IsShortQuestion(text)
                || text.EndsWith('：') || text.EndsWith(':'))
                _sawFocusItems = true;
        }
        if (_bodyDone) return;
        _bodyDone = blocks[i] is Table || _ending switch
        {
            Ending.AfterParagraph => blocks[i] is Paragraph,
            Ending.AfterQuestions => IsProse(i) && Paragraph(i).Kind is "item" or "item-titled" or "q-item" or "b-item",
            Ending.AfterFigure => IsProse(i) && Paragraph(i).Kind is "fig-caption",
            _ => false,
        };
    }

    public void Close() => Kind = null;

    private bool IsProse(int i) => blocks[i] is Paragraph p && !MathSyntax.IsDisplayBlock(p.Text);

    private static bool IsShortQuestion(string text)
    {
        var t = text.TrimEnd();
        return t.Length is > 0 and <= 60 && (t[^1] is '？' or '?') && !t.Contains('。');
    }
}
