using System.Text;
using System.Text.RegularExpressions;

namespace Suban;

/// <summary>书稿格式检查的一条问题，精确指到卷与行。</summary>
public sealed record FormatIssue(string Volume, int Line, string Code, string Message, string Fix);

/// <summary>
/// 古籍与读者书稿共用的正文文本解析与格式检查。
/// ReadVolume / Chunks / Classify / SplitNotes / PlainText 为单一真相源：
/// 书稿检查通过的，上架后阅读页排出来逐字相同。
/// </summary>
public static partial class TextFormat
{
    public const int MaxVolumeChars = 200_000;
    public const int MaxWorkVolumes = 100;
    public const int MaxWorkChars = 2_000_000;
    public const int MaxCheckIssues = 200;

    internal sealed record Chunk(string Text, int Line);

    public static Volume ReadVolume(string file, string text, bool notesInline)
    {
        var chunks = Chunks(text);
        if (chunks.Count == 0)
            throw new InvalidDataException($"{file} 内容为空。");
        var title = VolumeTitle().Match(chunks[0]);
        if (!title.Success)
            throw new InvalidDataException($"{file} 开头没有书名。");

        var blocks = Body(chunks.Skip(1), c => notesInline ? SplitNotes(c) : [Classify(c)]);
        return new Volume(Path.GetFileNameWithoutExtension(file), title.Groups[1] is { Length: > 0 } t ? t.Value : WholeBook, [.. Place(blocks)]);
    }

    /// <summary>只有一篇、开头没写卷名的，卷名就用这个。</summary>
    public const string WholeBook = "全书";

    /// <summary>
    /// 逐段解析正文。标题按出现次序编号；「::: 诗」「::: 剧本」与「:::」之间的段落按诗节、话剧排，
    /// 这两行是排版标记，和「---」一样不计入原文；其余段落交给 <paramref name="plain"/>。
    /// </summary>
    internal static IEnumerable<Block> Body(IEnumerable<string> chunks, Func<string, IEnumerable<Block>> plain)
    {
        var headings = 0;
        var region = ReadingProfile.Auto;
        foreach (var c in chunks.SelectMany(SplitFences))
        {
            if (Fence(c) is { } fence)
            {
                region = fence;
                continue;
            }
            if (c.StartsWith('#'))
            {
                yield return new Heading($"p{++headings}", c.TakeWhile(x => x == '#').Count(), c.TrimStart('#').Trim());
                continue;
            }
            // 诗和剧本中间的旁注、脚注仍是注，照常挂到前一段。
            var blocks = region == ReadingProfile.Auto ? plain(c)
                : c == "---" || TextbookFootnotes.LooksLikeNote(c) ? [Classify(c)]
                : region == ReadingProfile.Poetry ? [PoetryBlock(c)]
                : SpokenLines(c);
            foreach (var b in blocks) yield return b;
        }
    }

    /// <summary>区块标记的种类：开头是诗或剧本，收尾是 <see cref="ReadingProfile.Auto"/>；不是标记则为 null。</summary>
    private static ReadingProfile? Fence(string line)
    {
        if (!line.StartsWith(":::", StringComparison.Ordinal)) return null;
        return line[3..].Trim() switch
        {
            "" => ReadingProfile.Auto,
            "诗" or "詩" or "诗词" or "詩詞" or "poetry" => ReadingProfile.Poetry,
            "剧本" or "劇本" or "戏剧" or "戲劇" or "drama" => ReadingProfile.Drama,
            _ => null,
        };
    }

    /// <summary>标记紧贴着正文写、中间没有空行时，也把它单独拆出来。</summary>
    private static IEnumerable<string> SplitFences(string chunk)
    {
        if (!chunk.Contains(":::", StringComparison.Ordinal)) return [chunk];
        var parts = new List<string>();
        var held = new List<string>();
        void Flush()
        {
            if (held.Count > 0) parts.Add(string.Join('\n', held));
            held.Clear();
        }
        foreach (var line in chunk.Split('\n'))
        {
            if (Fence(line) is null)
            {
                held.Add(line);
                continue;
            }
            Flush();
            parts.Add(line);
        }
        Flush();
        return parts;
    }

    /// <summary>几句台词只隔一个换行时拆成各自一段。段与段之间本来就占一字，拆开不改变字位。</summary>
    private static IEnumerable<Block> SpokenLines(string chunk)
    {
        var lines = chunk.Split('\n');
        return lines.Length > 1 && lines.All(l => DramaStageCue().IsMatch(l) || SplitSpeaker(l) is not null)
            ? lines.Select(DramaBlock)
            : [DramaBlock(chunk)];
    }

    /// <summary>台词开头的角色名（「周萍　」「HAMLET: 」），连同后面的分隔符一起；认不出则为 null。</summary>
    public static string? SplitSpeaker(string line)
    {
        var m = Speaker().Match(line);
        return m.Success ? m.Groups[1].Value : null;
    }

    public static IEnumerable<Block> Place(IEnumerable<Block> blocks)
    {
        var at = 0;
        foreach (var b in blocks)
        {
            if (b is Gloss or CommentaryGroup or Illustration or CustomBlock or Divider)
            {
                yield return b;
                continue;
            }
            yield return b with { At = at };
            at += Count(PlainText(b)) + 1;
        }
    }

    public static int Count(string text) => text.EnumerateRunes().Count();

    public static string PlainText(Block b) => b switch
    {
        Heading h => h.Text,
        Verse v => v.Text,
        Note n => n.Label + n.Text,
        Paragraph p => p.Text,
        Case c => c.Luck.Count == 0
            ? string.Join('　', c.Pillars)
            : string.Join('　', c.Pillars) + "\n" + string.Join('　', c.Luck),
        Table t => string.Join('\n', t.Rows.Select(r => string.Join('|', r))),
        Stanza st => (st.Label is { Length: > 0 } lbl ? lbl + "\n" : "") + string.Join('\n', st.Lines),
        DramaCue dc => dc.Text,
        DramaLine dl => (dl.Aria is { Length: > 0 } aria ? aria + " " : "") + dl.Text,
        _ => "",
    };

    public static Block Classify(string chunk)
    {
        if (chunk == "---") return new Divider();
        if (chunk == "……") return new Elision();
        // 卷内缺页和节选删节分开标明。页码属编校说明，不计入原文字数与检索。
        if (chunk.StartsWith("……〔", StringComparison.Ordinal) && chunk.EndsWith('〕')
            && int.TryParse(chunk.AsSpan(3, chunk.Length - 4), System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var page) && page > 0)
            return new Elision(page);
        if (chunk.StartsWith("> ")) return new Verse(chunk[2..]);
        if (CaseText().IsMatch(chunk))
        {
            var lines = chunk.Split('\n');
            return new Case(lines[0].Split('　'), lines[1].Split('　'));
        }
        if (TryParseFourPillarCase(chunk, out var fourOnly))
            return fourOnly;
        if (chunk.StartsWith('|'))
            return new Table([.. chunk.Split('\n').Where((l, i) => !IsTableRule(l, i)).Select(SplitTableCells)]);
        var note = NoteLabel().Match(chunk);
        if (note.Success) return new Note(note.Value, chunk[note.Length..], Annotations.AuthorKeyOf(note.Value));
        return StandaloneParen().IsMatch(chunk) ? new Note("", chunk, "aside") : new Paragraph(chunk);
    }

    /// <summary>「赋文（注）赋文（注）」拆成一句赋文、一段注（合法注音括号留在赋文内排 ruby）。一个字也不丢。</summary>
    public static IEnumerable<Block> SplitNotes(string chunk)
    {
        var rubies = chunk.Contains('（') ? RubySyntax.FindSpans(chunk) : [];
        var depth = 0;
        var inRubyParen = false;
        var start = 0;
        var runeIdx = 0;
        for (var i = 0; i <= chunk.Length; i++)
        {
            var isOpen = i < chunk.Length && chunk[i] == '（';
            var isClose = i < chunk.Length && chunk[i] == '）';
            var opens = false;
            var closes = false;
            if (isOpen)
            {
                if (depth == 0 && rubies.Any(r => r.Open == runeIdx))
                    inRubyParen = true;
                else if (!inRubyParen && depth++ == 0)
                    opens = true;
            }
            else if (isClose)
            {
                if (inRubyParen)
                    inRubyParen = false;
                else if (--depth == 0)
                    closes = true;
            }
            var cut = closes ? i + 1 : i;
            if ((opens || closes || i == chunk.Length) && cut > start)
            {
                var part = chunk[start..cut];
                yield return part[0] == '（' ? new Note("", part, "inline_note") : new Verse(part);
                start = cut;
            }
            if (i < chunk.Length && !char.IsLowSurrogate(chunk[i])) runeIdx++;
        }
    }

    public static List<string> Chunks(string text) =>
        [.. text.ReplaceLineEndings("\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries).Select(c => c.Trim('\n')).Where(c => c != "")];

    /// <summary>按空行分段并保留每段首行在原文里的 1-based 行号，分段结果与 <see cref="Chunks"/> 逐段一致。</summary>
    internal static List<Chunk> ChunksWithLines(string raw)
    {
        var text = raw.ReplaceLineEndings("\n");
        var result = new List<Chunk>();
        var idx = 0;
        var line = 1;
        while (idx < text.Length)
        {
            var nextSep = text.IndexOf("\n\n", idx, StringComparison.Ordinal);
            var end = nextSep < 0 ? text.Length : nextSep;
            var slice = text[idx..end];
            var trimStart = 0;
            while (trimStart < slice.Length && slice[trimStart] == '\n') trimStart++;
            var trimEnd = slice.Length;
            while (trimEnd > trimStart && slice[trimEnd - 1] == '\n') trimEnd--;
            if (trimEnd > trimStart)
            {
                result.Add(new(slice[trimStart..trimEnd], line + trimStart));
            }
            for (var k = idx; k < end; k++)
                if (text[k] == '\n') line++;
            if (nextSep < 0) break;
            idx = nextSep + 2;
            line += 2;
        }
        return result;
    }

    /// <summary>
    /// 检查书稿一卷的格式（方案第 5 章）。返回带卷号与行号的问题清单（至多 200 条）以及试排出的 Volume（有严重错误时仍尽量试排）。
    /// 只查格式，不判断内容。
    /// </summary>
    public static (IReadOnlyList<FormatIssue> Issues, Volume? Volume) CheckWorkVolume(
        string volumeSlug, string markdown, string? expectedTitle, bool notesInline)
    {
        var issues = new List<FormatIssue>();
        void Add(int line, string code, string msg, string fix)
        {
            if (issues.Count < MaxCheckIssues)
                issues.Add(new(volumeSlug, line, code, msg, fix));
        }

        var normalized = (markdown ?? "").ReplaceLineEndings("\n");
        var chunks = ChunksWithLines(normalized);
        if (chunks.Count == 0)
        {
            Add(1, "empty_volume", "这一卷没有任何正文内容。", "写上「# 书名 卷名」和正文段落。");
            return (issues, null);
        }

        // 1. 卷首标题必须是「# 书名 卷名」（单行），且书名与说明一致
        var first = chunks[0];
        var firstLines = first.Text.Split('\n');
        var titleMatch = WorkVolumeHeader().Match(firstLines[0]);
        if (firstLines.Length > 1 || !titleMatch.Success)
        {
            Add(first.Line, "bad_title", "开头第一行必须是「# 书名 卷名」，且与正文之间空一行。", "改成单独一行「# 书名 卷一」，后面空一行再写正文。");
        }
        else if (!string.IsNullOrWhiteSpace(expectedTitle))
        {
            var foundBook = titleMatch.Groups[1].Value;
            // 书名中间不能带半角空格；如果书名里无空格则要求逐字匹配，否则检查前缀匹配。
            var expectedTrim = expectedTitle.Trim();
            if (!expectedTrim.Contains(' ') && foundBook != expectedTrim)
            {
                Add(first.Line, "title_mismatch", $"卷首书名「{foundBook}」与书稿说明里的「{expectedTrim}」不一致。", $"把开头改为「# {expectedTrim} {titleMatch.Groups[2].Value}」。");
            }
            else if (expectedTrim.Contains(' ') && !firstLines[0].StartsWith($"# {expectedTrim} ", StringComparison.Ordinal))
            {
                Add(first.Line, "title_mismatch", $"卷首书名与书稿说明里的「{expectedTrim}」不一致。", $"把开头改为「# {expectedTrim} 卷名」。");
            }
        }

        if (chunks.Count <= 1)
            Add(first.Line, "empty_volume", "卷首标题之后没有任何正文段落。", "在标题后空一行，补上正文内容。");

        // 2. 逐段检查格式问题
        var openFence = 0;
        for (var ci = 1; ci < chunks.Count && issues.Count < MaxCheckIssues; ci++)
        {
            var c = chunks[ci];
            var chunkLines = c.Text.Split('\n');

            // 诗、剧本区块标记
            for (var li = 0; li < chunkLines.Length; li++)
            {
                if (!chunkLines[li].StartsWith(":::", StringComparison.Ordinal)) continue;
                var at = c.Line + li;
                switch (Fence(chunkLines[li]))
                {
                    case null:
                        Add(at, "bad_region", "「:::」后面只能写「诗」或「剧本」。", "改成「::: 诗」或「::: 剧本」，区块结束处单独写一行「:::」。");
                        break;
                    case ReadingProfile.Auto:
                        if (openFence == 0)
                            Add(at, "bad_region", "这里的「:::」没有对应的开头。", "在这一段前面补上「::: 诗」或「::: 剧本」，或删掉这一行。");
                        openFence = 0;
                        break;
                    default:
                        if (openFence > 0)
                            Add(openFence, "bad_region", "这个区块没有写结尾就开始了下一个。", "在区块结束处单独写一行「:::」。");
                        openFence = at;
                        break;
                }
            }
            if (chunkLines.All(l => Fence(l) is not null)) continue;

            // 代码块
            if (c.Text.StartsWith("```", StringComparison.Ordinal) || c.Text.StartsWith("~~~", StringComparison.Ordinal))
            {
                Add(c.Line, "unsupported_syntax", "书稿正文不支持代码块。", "改为普通段落或表格。");
                continue;
            }

            // 标题层级与空格
            if (c.Text.StartsWith('#'))
            {
                if (chunkLines.Length > 1)
                    Add(c.Line, "heading_multiline", "小节标题必须单独成段，与正文之间空一行。", "在标题后加一个空行。");
                var hashes = c.Text.TakeWhile(x => x == '#').Count();
                if (hashes == 1)
                    Add(c.Line, "extra_h1", "正文中不能再出现一级标题（#）。", "改为二级（##）或三级（###）标题。");
                else if (hashes > 3)
                    Add(c.Line, "heading_too_deep", $"不支持 {hashes} 级标题，书稿最多到三级（###）。", "改为 ## 或 ### 标题。");
                if (c.Text.Length <= hashes || c.Text[hashes] != ' ')
                    Add(c.Line, "heading_space", "标题的 # 号后面必须有一个半角空格。", "在 # 号与标题文字之间加一个半角空格。");
                else if (string.IsNullOrWhiteSpace(c.Text[(hashes + 1)..]))
                    Add(c.Line, "heading_empty", "标题不能为空。", "补上小节题目，或删掉这一行。");
                continue;
            }

            // 分隔线
            if (HorizontalRule().IsMatch(c.Text))
            {
                Add(c.Line, "unsupported_syntax", "书稿不支持水平分隔线。", "删掉分隔线，用小节标题或空行分段。");
                continue;
            }

            // 表格检查
            if (c.Text.StartsWith('|'))
            {
                CheckTable(c, Add);
                CheckNoHtmlOrImage(c, Add);
                CheckParens(c, Add);
                continue;
            }

            // 命例检查：正常命例通过 CaseText 或四柱单行；长得像命例但没排成则报错
            if (CaseText().IsMatch(c.Text) || TryParseFourPillarCase(c.Text, out _))
                continue;
            if (LooksLikeBadCase(c.Text))
            {
                Add(c.Line, "bad_case", "这段看起来像命例，但格式不对（四柱须四个两字干支、用全角空格「　」分隔，第二行为大运）。", "四柱一行四柱、大运一行，各柱之间改用全角空格「　」。");
                continue;
            }

            // 无序/有序列表
            if (ListLine().IsMatch(c.Text))
                Add(c.Line, "unsupported_syntax", "书稿正文不支持 Markdown 列表。", "改写成普通段落或 Markdown 表格。");

            // 加粗、脚注
            if (BoldSyntax().IsMatch(c.Text))
                Add(c.Line, "unsupported_syntax", "书稿正文不支持 Markdown 加粗（** 或 __）。", "去掉加粗标记，经文请用「> 」开头。");
            if (FootnoteSyntax().IsMatch(c.Text))
                Add(c.Line, "unsupported_syntax", "书稿正文不支持 Markdown 脚注（[^1]）。", "改用全角括号（）夹注或「原注：」段落。");

            // HTML 标签、图片
            CheckNoHtmlOrImage(c, Add);

            // 括号配对与嵌套（全角双行小字）
            CheckParens(c, Add);
        }

        if (openFence > 0)
            Add(openFence, "bad_region", "这个区块一直到卷末都没有结尾。", "在区块结束处单独写一行「:::」。");

        // 3. 字数与空正文检查（用实际解析结果核算）
        Volume? parsed = null;
        if (chunks.Count > 0 && VolumeTitle().IsMatch(chunks[0].Text))
        {
            try
            {
                parsed = ReadVolume($"{volumeSlug}.md", normalized, notesInline);
                var chars = parsed.Runes.Length;
                if (chars == 0)
                    Add(first.Line, "empty_volume", "这一卷没有可显示的正文文字。", "补充正文段落。");
                else if (chars > MaxVolumeChars)
                    Add(first.Line, "volume_too_long", $"这一卷共有 {chars} 字，超过单卷上限 {MaxVolumeChars} 字。", "请拆分成多卷。");
            }
            catch (InvalidDataException e)
            {
                Add(first.Line, "parse_error", e.Message, "按书稿格式说明修正后再试排。");
            }
        }

        return (issues, parsed);
    }

    private static void CheckTable(Chunk c, Action<int, string, string, string> add)
    {
        var lines = c.Text.Split('\n');
        if (lines.Length < 2)
        {
            add(c.Line, "bad_table", "表格缺少分隔行和数据行。", "在表头下一行补上「|---|---|」分隔行。");
            return;
        }
        var hasRule = false;
        int? cols = null;
        for (var i = 0; i < lines.Length; i++)
        {
            var l = lines[i].Trim();
            if (!l.StartsWith('|'))
            {
                add(c.Line + i, "bad_table", "表格每一行都要以「|」开头。", "补齐这一行的「|」，或用空行把后面的正文分开。");
                continue;
            }
            var cells = SplitTableCells(l);
            if (IsTableRule(l, i))
            {
                hasRule = true;
                if (cols is not null && cells.Length != cols.Value)
                    add(c.Line + i, "bad_table", $"表格分隔行有 {cells.Length} 栏，与表头的 {cols.Value} 栏不一致。", "让分隔行栏数与表头一致。");
                continue;
            }
            if (cols is null) cols = cells.Length;
            else if (cells.Length != cols.Value)
                add(c.Line + i, "bad_table", $"表格这一行有 {cells.Length} 栏，与第一行的 {cols.Value} 栏不一致。", "补齐或删去多余的「|」，让各行栏数相同。");
        }
        if (!hasRule)
            add(c.Line + 1, "bad_table", "表格缺少「|---|---|」分隔行。", "在表头下面补上一行「|---|---|」。");
    }

    private static void CheckNoHtmlOrImage(Chunk c, Action<int, string, string, string> add)
    {
        var lines = c.Text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var l = lines[i];
            if (MarkdownImage().IsMatch(l))
                add(c.Line + i, "image_not_allowed", "书稿不支持插入图片。", "删掉图片标记，改用文字说明。");
            if (HtmlTag().IsMatch(l))
                add(c.Line + i, "html_not_allowed", "书稿正文不支持 HTML 标签。", "去掉 HTML 标签，使用纯文本或书稿支持的标记。");
        }
    }

    private static void CheckParens(Chunk c, Action<int, string, string, string> add)
    {
        var lines = c.Text.Split('\n');
        var depth = 0;
        var openLine = c.Line;
        var reportedNest = false;
        var reportedExtraClose = false;
        for (var i = 0; i < lines.Length; i++)
        {
            foreach (var ch in lines[i])
            {
                if (ch == '（')
                {
                    if (depth == 0) openLine = c.Line + i;
                    depth++;
                    if (depth > 1 && !reportedNest)
                    {
                        reportedNest = true;
                        add(c.Line + i, "nested_paren", "全角括号里的夹注不能再套一层全角括号。", "去掉内层括号，或把内层文字直接并入夹注。");
                    }
                }
                else if (ch == '）')
                {
                    if (depth == 0)
                    {
                        if (!reportedExtraClose)
                        {
                            reportedExtraClose = true;
                            add(c.Line + i, "unmatched_paren", "出现了多余的右括号「）」，缺少配对的「（」。", "补上配对的左括号「（」，或删去多余的「）」。");
                        }
                    }
                    else depth--;
                }
            }
        }
        if (depth > 0)
            add(openLine, "unmatched_paren", "左括号「（」没有配对的右括号「）」。", "补上配对的右括号「）」。");
    }

    private static bool LooksLikeBadCase(string chunk)
    {
        var lines = chunk.Split('\n');
        if (lines.Length != 2) return false;
        var p1 = lines[0].Split([' ', '　', '\t'], StringSplitOptions.RemoveEmptyEntries);
        var p2 = lines[1].Split([' ', '　', '\t'], StringSplitOptions.RemoveEmptyEntries);
        if (p1.Length < 2 || p1.Length > 5 || p2.Length < 1) return false;
        return p1.All(IsGanZhi) && p2.All(IsGanZhi);
    }

    private static bool TryParseFourPillarCase(string chunk, out Case result)
    {
        result = null!;
        if (!CaseFourOnlyText().IsMatch(chunk)) return false;
        var parts = chunk.Split('　');
        Span<int> orders = stackalloc int[4];
        for (var i = 0; i < 4; i++)
        {
            var s = CaseChart.StemIndex(parts[i][0]);
            var b = CaseChart.BranchIndex(parts[i][1]);
            var ord = CaseChart.JiaziOrder(s, b);
            if (ord < 0) return false;
            orders[i] = ord;
        }
        // 排除顺次连数的六十甲子序列表（如「甲子　乙丑　丙寅　丁卯」）
        if (orders[1] == (orders[0] + 1) % 60
            && orders[2] == (orders[1] + 1) % 60
            && orders[3] == (orders[2] + 1) % 60)
            return false;
        result = new Case(parts, []);
        return true;
    }

    private static bool IsGanZhi(string s) =>
        s.Length == 2
        && "甲乙丙丁戊己庚辛壬癸".Contains(s[0])
        && "子丑寅卯辰巳午未申酉戌亥".Contains(s[1]);

    [GeneratedRegex(@"^# \S+(?: (.+))?$")]
    internal static partial Regex VolumeTitle();

    [GeneratedRegex(@"^# (\S+) (.+)$")]
    private static partial Regex WorkVolumeHeader();

    [GeneratedRegex(@"^(?:(?:原[注註]|任氏[曰日]|(?:[呂吕丁楊杨虞]|丁楊)曰)[：；:;，]|虞：|(?:王廷光|李仝|[釋释]?[曇昙][瑩莹])曰[：；:;，]?)")]
    private static partial Regex NoteLabel();

    [GeneratedRegex(@"^(..　){3}..\n(..　)+..$")]
    private static partial Regex CaseText();

    [GeneratedRegex(@"^(?:[甲乙丙丁戊己庚辛壬癸][子丑寅卯辰巳午未申酉戌亥]　){3}[甲乙丙丁戊己庚辛壬癸][子丑寅卯辰巳午未申酉戌亥]$")]
    private static partial Regex CaseFourOnlyText();

    private static string[] SplitTableCells(string line)
    {
        var s = line.AsSpan().Trim();
        if (s.Length > 0 && s[0] == '|') s = s[1..];
        if (s.Length > 0 && s[^1] == '|') s = s[..^1];
        var parts = s.ToString().Split('|');
        for (var i = 0; i < parts.Length; i++) parts[i] = parts[i].Trim();
        return parts;
    }

    /// <summary>分隔行只可能是表头下面那一行（或没有表头时的第一行）；再往下的「| - | - |」是填了短横的数据。</summary>
    private static bool IsTableRule(string line, int index) => index <= 1 && TableRule().IsMatch(line);

    // 遵循 GFM 表格分隔行规范：至少含一个「|」且每栏分隔段均含至少一个「-」，避免把留空数据行「| | | |」误判为分隔线。
    [GeneratedRegex(@"^\s*(?:\|\s*:?-+:?\s*(?:\|\s*:?-+:?\s*)*\|?|:?-+:?\s*(?:\|\s*:?-+:?\s*)+\|?)\s*$")]
    private static partial Regex TableRule();

    // 《三命通会》常把几条独立按语连排成一段。这一整段没有可依附的正文，
    // 仍按原书按语显示，避免收起成一排没有上下文的圆点。段与字位均不拆。
    [GeneratedRegex(@"^（[^（）]+）(?:\s*（[^（）]+）)*$")]
    private static partial Regex StandaloneParen();

    [GeneratedRegex(@"^(?:[-*_]\s*){3,}$")]
    private static partial Regex HorizontalRule();

    [GeneratedRegex(@"(?m)^(?:[-*+]\s+|\d+\.\s+)")]
    private static partial Regex ListLine();

    [GeneratedRegex(@"\*\*[^*\n]+\*\*|__[^_\n]+__")]
    private static partial Regex BoldSyntax();

    [GeneratedRegex(@"\[\^[^\]\s]+\]")]
    private static partial Regex FootnoteSyntax();

    [GeneratedRegex(@"!\[[^\]]*\]\([^)]*\)")]
    private static partial Regex MarkdownImage();

    [GeneratedRegex(@"<\s*/?\s*[a-zA-Z][a-zA-Z0-9-]*(\s[^>]*)?>")]
    private static partial Regex HtmlTag();

    /// <summary>
    /// 按指定文学文体档位解析单卷 Markdown 正文，确保诗词分节/词阕、戏曲科介与曲牌唱词、
    /// 现代小说、古文与多语原典同样遵循零 Rune 字位偏移不变量。
    /// </summary>
    public static Volume ReadLiteraryVolume(string slug, string title, string markdown, ReadingProfile profile, bool notesInline = false)
    {
        var normalized = (markdown ?? "").ReplaceLineEndings("\n");
        var chunks = Chunks(normalized);
        if (chunks.Count == 0)
            return new Volume(slug, title, []);

        var startIdx = 0;
        var resolvedTitle = title;
        if (chunks[0].StartsWith("# ", StringComparison.Ordinal))
        {
            var h1 = chunks[0][2..].Trim();
            if (string.IsNullOrWhiteSpace(resolvedTitle) && h1.Length > 0)
                resolvedTitle = h1;
            startIdx = 1;
        }

        var raw = Body(chunks.Skip(startIdx), c => profile switch
        {
            ReadingProfile.Poetry => c == "---" || TextbookFootnotes.LooksLikeNote(c) ? [Classify(c)] : [PoetryBlock(c)],
            ReadingProfile.Drama => c == "---" || TextbookFootnotes.LooksLikeNote(c) ? [Classify(c)] : [DramaBlock(c)],
            _ => notesInline ? SplitNotes(c) : [Classify(c)],
        });

        return new Volume(slug, string.IsNullOrWhiteSpace(resolvedTitle) ? "正文" : resolvedTitle, [.. Place(raw)]);
    }

    private static Block PoetryBlock(string c)
    {
        if (c.StartsWith("> ", StringComparison.Ordinal))
            return new Stanza([.. c.Split('\n').Select(l => l.StartsWith("> ", StringComparison.Ordinal) ? l[2..] : l.TrimStart('>').TrimStart())]);
        if (c.StartsWith('|')) return Classify(c);
        var lines = c.Split('\n');
        // 散曲曲牌首行如「【仙吕·赏花时】」自动作为节题
        return lines.Length > 1 && AriaHeader().IsMatch(lines[0])
            ? new Stanza(lines[1..], lines[0].Trim())
            : new Stanza(lines);
    }

    private static Block DramaBlock(string c)
    {
        if (DramaStageCue().IsMatch(c)) return new DramaCue(c);
        var aria = DramaAriaPrefix().Match(c);
        if (aria.Success) return new DramaLine(aria.Groups[2].Value.Trim(), aria.Groups[1].Value, IsVerse: true);
        return c.StartsWith("> ", StringComparison.Ordinal)
            ? new DramaLine(c[2..], null, IsVerse: true)
            : new DramaLine(c, null, IsVerse: c.Contains('\n'));
    }

    [GeneratedRegex(@"^【[^】]+】$")]
    private static partial Regex AriaHeader();

    [GeneratedRegex(@"^([^\s，。、；：:！？…（）()〔〕“”「」《》]{1,8}(?:　+|[：:]\s*)|[A-Z][A-Za-z.’' \-]{0,24}:\s+)(?=\S)")]
    private static partial Regex Speaker();

    [GeneratedRegex(@"^(?:〔[^〕]+〕|（[^（）]+）|［[^］]+］|\[[^\]]+\])$")]
    private static partial Regex DramaStageCue();

    [GeneratedRegex(@"^(?:\*\*)?(【[^】]+】)(?:\*\*)?\s*(.+)$", RegexOptions.Singleline)]
    private static partial Regex DramaAriaPrefix();
}
