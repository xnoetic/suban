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

    private readonly ModernParagraph?[] _paragraphs = new ModernParagraph?[blocks.Count];
    private int _level;
    private Ending _ending;
    private bool _bodyDone;

    /// <summary>正开着的栏目种类；没有则为 null。</summary>
    public string? Kind { get; private set; }

    /// <summary>第 <paramref name="i"/> 段的语义分类。一段会被问到几次，只算一遍。</summary>
    public ModernParagraph Paragraph(int i) => _paragraphs[i] ??= ReaderView.ClassifyModernParagraph(
        ((Paragraph)blocks[i]).Text,
        nextIsTable: i + 1 < blocks.Count && blocks[i + 1] is Table,
        prevIsTable: i > 0 && blocks[i - 1] is Table);

    public bool EndsBefore(int i, bool startsAnother, bool absorbed)
    {
        if (Kind is null) return false;
        if (startsAnother || blocks[i] is Divider) return true;
        if (blocks[i] is Heading h) return h.Level <= _level;
        if (!_bodyDone || absorbed || !IsProse(i)) return false;
        var kind = Paragraph(i).Kind;
        return _ending switch
        {
            Ending.AfterParagraph => true,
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
        _ending = rubric.Kind switch
        {
            "method" when Starts("学习聚焦", "學習聚焦", "学习目标", "學習目標") => Ending.AfterParagraph,
            "think" when Starts("思考与讨论", "思考與討論") => Ending.AfterQuestions,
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
        if (Kind is null || _bodyDone || absorbed) return;
        _bodyDone = blocks[i] is Table || _ending switch
        {
            Ending.AfterParagraph => blocks[i] is Paragraph,
            Ending.AfterQuestions => IsProse(i) && Paragraph(i).Kind is "item" or "item-titled" or "q-item",
            Ending.AfterFigure => IsProse(i) && Paragraph(i).Kind is "fig-caption",
            _ => false,
        };
    }

    public void Close() => Kind = null;

    private bool IsProse(int i) => blocks[i] is Paragraph p && !MathSyntax.IsDisplayBlock(p.Text);
}
