using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Suban;

/// <summary>单条教材弹出式注释（课下注释、行内/独立旁注、学习提示或选学说明）。</summary>
public sealed record FootnoteItem(
    string Id,
    string Kind,
    string Layer,
    string Tone,
    string Marker,
    string DisplayMark,
    string Label,
    string? Badge,
    string? Lemma,
    string Body,
    int SourceBlockAt,
    int TargetBlockAt);

/// <summary>下发给前端 annotations.js / sidenotes.js 的精简教材注释结构。</summary>
public sealed record FootnoteDto(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("layer")] string Layer,
    [property: JsonPropertyName("tone")] string Tone,
    [property: JsonPropertyName("marker")] string Marker,
    [property: JsonPropertyName("displayMark")] string DisplayMark,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("badge"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Badge,
    [property: JsonPropertyName("lemma"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Lemma,
    [property: JsonPropertyName("body")] string Body,
    [property: JsonPropertyName("sourceAt")] int SourceBlockAt);

/// <summary>被折叠为弹出注释的整节「注释」区域（如 `### 注释` 至本节最后一条注）。</summary>
public sealed record FootnoteSection(int HeadingAt, int LastBlockAt, int Count, string SummaryLabel);

/// <summary>单卷教材注释抽取结果，保证所有偏移按 Rune 计、零字符漂移。</summary>
public sealed record TextbookFootnoteResult(
    IReadOnlyDictionary<int, IReadOnlyList<TextSpan>> SpansByBlockAt,
    IReadOnlyList<FootnoteItem> Footnotes,
    IReadOnlyDictionary<int, IReadOnlyList<string>> AttachedByAt,
    IReadOnlyDictionary<int, string> StandaloneByAt,
    IReadOnlySet<int> AbsorbedBlockAts,
    IReadOnlyList<FootnoteSection> Sections)
{
    public static readonly TextbookFootnoteResult Empty = new(
        new Dictionary<int, IReadOnlyList<TextSpan>>(),
        [],
        new Dictionary<int, IReadOnlyList<string>>(),
        new Dictionary<int, string>(),
        new HashSet<int>(),
        []);
}

/// <summary>
/// 编号脚注与弹出式注释抽取器（默认作用于非书稿的现代/民国书目，亦可通过 <see cref="Book.EnableTextbookFootnotes"/> 为古典、小说等文体显式启用或关闭）：
/// 1. 作用域化「## 注释 / ### 注释 / #### 注释」节：把正文与标题里的 ①–㊿ / ❶–❿ / [1]–[999] 记号与下方释义一一配对，折叠原注释节（保留 DOM 与字位）；
/// 2. 局部编号脚注与选学星号注：配对文内记号与紧随其后的（注①：…）/（旁注 ❶：…）/ ① 证明从略… / （注：标有 * 的内容…）；
/// 3. 旁注与学习提示：把行内与独立的（旁注：…）/（提示：…）/ 旁注：… / 思考（旁注）：… 挂接为弹出注释（保留 KaTeX 公式与零字位偏移）。
/// </summary>
public static partial class TextbookFootnotes
{
    public static TextbookFootnoteResult Extract(Book book, Volume volume)
    {
        if (!book.UsesTextbookFootnotes)
            return TextbookFootnoteResult.Empty;

        var isModern = book.EffectiveProfile == ReadingProfile.ModernProse;

        var blocks = volume.Blocks;
        if (blocks.Count == 0)
            return TextbookFootnoteResult.Empty;

        var spansByAt = new Dictionary<int, List<TextSpan>>();
        var footnotes = new List<FootnoteItem>();
        var attachedByAt = new Dictionary<int, List<string>>();
        var standaloneByAt = new Dictionary<int, string>();
        var absorbedAts = new HashSet<int>();
        var sections = new List<FootnoteSection>();
        var sectionBlockIndices = new HashSet<int>();
        var seq = 0;

        string NextId() => $"fn{++seq}";

        void AddSpan(int blockAt, TextSpan span)
        {
            if (!spansByAt.TryGetValue(blockAt, out var list))
                spansByAt[blockAt] = list = [];
            // 不允许与已有脚注区间重叠
            if (list.Any(existing => span.Start < existing.End && span.End > existing.Start))
                return;
            list.Add(span);
        }

        void AttachTo(int targetAt, string fnId)
        {
            if (!attachedByAt.TryGetValue(targetAt, out var list))
                attachedByAt[targetAt] = list = [];
            list.Add(fnId);
        }

        // === 第一步：作用域化「### 注释 / #### 注释」节 ===
        for (var hi = 0; hi < blocks.Count; hi++)
        {
            if (blocks[hi] is not Heading noteHeading || noteHeading.At < 0) continue;
            if (!IsFootnoteHeading(noteHeading.Text)) continue;

            // 所属篇/节范围：向上找到最近的上一级标题，且绝不越过前一个已吸收的「注释」节；
            // 同时记录紧邻的同级非注释标题，多篇合卷（## 篇一 + ## 篇二 + ## 注释）时优先在当前同级节内就近配对。
            var scopeStart = 0;
            var peerStart = -1;
            for (var k = hi - 1; k >= 0; k--)
            {
                if (sectionBlockIndices.Contains(k))
                {
                    scopeStart = k + 1;
                    break;
                }
                if (blocks[k] is Heading prevH)
                {
                    if (prevH.Level < noteHeading.Level)
                    {
                        scopeStart = k;
                        break;
                    }
                    if (peerStart < 0 && prevH.Level == noteHeading.Level && !IsFootnoteHeading(prevH.Text))
                        peerStart = k;
                }
            }

            // 本注释节持续到下一个同级或更高级标题之前
            var noteEnd = blocks.Count;
            for (var k = hi + 1; k < blocks.Count; k++)
            {
                if (blocks[k] is Heading nextH && nextH.Level <= noteHeading.Level)
                {
                    noteEnd = k;
                    break;
                }
            }

            // 提取本节内的每条编号释义（支持按空行分块，也支持单换行连写多条 ①…\n②… 及条内多行续写）
            var defs = new Dictionary<string, (int BlockIndex, int BlockAt, string? Lemma, string Body)>(StringComparer.Ordinal);
            var defOrder = new List<string>();
            var lastDefIdx = hi;
            for (var k = hi + 1; k < noteEnd; k++)
            {
                var raw = BlockBodyText(blocks[k]);
                if (string.IsNullOrEmpty(raw) || blocks[k].At < 0) continue;
                var blockMatched = false;
                string? curKey = null;
                List<string>? curLines = null;

                void FlushDef()
                {
                    if (curKey is null || curLines is null) return;
                    var rest = string.Join('\n', curLines).Trim();
                    if (rest.Length > 0)
                    {
                        var (lemma, body) = SplitLemma(rest);
                        if (!defs.ContainsKey(curKey))
                        {
                            defs[curKey] = (k, blocks[k].At, lemma, body);
                            defOrder.Add(curKey);
                        }
                        blockMatched = true;
                    }
                    curKey = null;
                    curLines = null;
                }

                foreach (var line in raw.Split('\n'))
                {
                    var m = NumberedDefLine().Match(line);
                    if (m.Success)
                    {
                        FlushDef();
                        curKey = m.Groups[1].Value;
                        curLines = [m.Groups[2].Value];
                    }
                    else if (curLines is not null)
                    {
                        curLines.Add(line);
                    }
                }
                FlushDef();
                if (blockMatched) lastDefIdx = k;
            }

            if (defs.Count == 0) continue;

            // 若紧邻上方存在同级篇题（如 ## 考亭 … ## 注释），先记录该同级节内已出现的记号，避免跨篇误吸前篇同号；
            // 该同级节未出现的记号（如 ## 一 … ① … ## 二 … ② … ## 注释）仍允许回溯到上级范围配对。
            HashSet<string>? peerKeys = null;
            if (peerStart > scopeStart)
            {
                peerKeys = new HashSet<string>(StringComparer.Ordinal);
                for (var bi = peerStart; bi < hi; bi++)
                {
                    if (sectionBlockIndices.Contains(bi) || blocks[bi].At < 0) continue;
                    var pText = Library.PlainText(blocks[bi]);
                    if (string.IsNullOrEmpty(pText)) continue;
                    foreach (Match pm in MarkerToken().Matches(pText))
                        if (defs.ContainsKey(pm.Value)) peerKeys.Add(pm.Value);
                }
                if (peerKeys.Count == 0) peerKeys = null;
            }

            // 在 [scopeStart, hi) 内扫描全部匹配到的内文/标题记号
            var fnIdByKey = new Dictionary<string, string>(StringComparer.Ordinal);
            var matchedKeys = new HashSet<string>(StringComparer.Ordinal);

            for (var bi = scopeStart; bi < hi; bi++)
            {
                if (sectionBlockIndices.Contains(bi)) continue;
                var blk = blocks[bi];
                if (blk.At < 0) continue;
                if (isModern && blk is Paragraph para && MathSyntax.IsDisplayBlock(para.Text)) continue;

                var text = Library.PlainText(blk);
                if (string.IsNullOrEmpty(text)) continue;

                var maths = isModern ? MathSyntax.FindSpans(text) : [];
                var runeMap = BuildRuneMap(text);
                var isHeading = blk is Heading;
                var isTable = blk is Table;

                foreach (Match m in MarkerToken().Matches(text))
                {
                    var key = m.Value;
                    if (!defs.TryGetValue(key, out var def)) continue;
                    if (bi < peerStart && peerKeys is not null && peerKeys.Contains(key)) continue;

                    var startRune = runeMap.RuneAt(m.Index);
                    var endRune = runeMap.RuneAt(m.Index + m.Length);
                    // 正文段落首字符的 ① 属于编号条目/例句，绝不是行内脚注记号
                    if (!isHeading && !isTable && startRune == 0) continue;
                    // 表格单元格首字符也不把编号条目误判成脚注
                    if (isTable && (startRune == 0 || text[m.Index - 1] is '|' or '\n')) continue;
                    if (OverlapsMath(startRune, endRune, maths)) continue;

                    if (!fnIdByKey.TryGetValue(key, out var fnId))
                    {
                        fnId = NextId();
                        fnIdByKey[key] = fnId;
                        matchedKeys.Add(key);
                        footnotes.Add(new FootnoteItem(
                            Id: fnId,
                            Kind: "footnote",
                            Layer: "footnote",
                            Tone: "zhe",
                            Marker: key,
                            DisplayMark: FormatDisplayMark(key),
                            Label: "注释",
                            Badge: key,
                            Lemma: def.Lemma,
                            Body: def.Body,
                            SourceBlockAt: def.BlockAt,
                            TargetBlockAt: blk.At));
                    }

                    AddSpan(blk.At, new TextSpan(startRune, endRune, InlineMarkKind.Footnote, fnId, "num"));
                }
            }

            if (matchedKeys.Count > 0)
            {
                for (var k = hi; k <= lastDefIdx; k++)
                {
                    sectionBlockIndices.Add(k);
                    if (blocks[k].At >= 0) absorbedAts.Add(blocks[k].At);
                }
                var lastAt = blocks[lastDefIdx].At;
                if (lastAt >= 0)
                    sections.Add(new FootnoteSection(noteHeading.At, lastAt, defs.Count, $"本篇注释 · {defs.Count} 条"));
            }
        }

        // === 第二步：局部编号脚注与选学星号注（常见于数理化生与历史教材） ===
        for (var i = 0; i < blocks.Count; i++)
        {
            if (sectionBlockIndices.Contains(i)) continue;
            var blk = blocks[i];
            if (blk.At < 0 || absorbedAts.Contains(blk.At)) continue;
            if (blk is not (Paragraph or Note or Stanza or DramaCue or DramaLine)) continue;

            var text = Library.PlainText(blk);
            if (string.IsNullOrEmpty(text)) continue;

            // 2a. 选学星号注：（注：标有 * 的内容为选学内容……）或 注：标有“*”的内容……
            var starMatch = StarFootnoteBlock().Match(text);
            if (starMatch.Success)
            {
                var body = (starMatch.Groups[1].Success ? starMatch.Groups[1].Value : starMatch.Groups[2].Value).Trim();
                if (TryAnchorStarHeading(blocks, i, sectionBlockIndices, out var targetHeading, out var starStart, out var starEnd))
                {
                    var fnId = NextId();
                    footnotes.Add(new FootnoteItem(
                        Id: fnId,
                        Kind: "footnote",
                        Layer: "footnote",
                        Tone: "zhe",
                        Marker: "*",
                        DisplayMark: "*",
                        Label: "选学说明",
                        Badge: "*",
                        Lemma: null,
                        Body: body,
                        SourceBlockAt: blk.At,
                        TargetBlockAt: targetHeading!.At));
                    AddSpan(targetHeading.At, new TextSpan(starStart, starEnd, InlineMarkKind.Footnote, fnId, "num"));
                    absorbedAts.Add(blk.At);
                    continue;
                }
            }

            // 2b. 显式带编号的局部注释：（注①：…）、注①：…、（旁注 ❶：…）、旁注 ❶：…
            var localNum = LocalNumberedNote().Match(text);
            if (localNum.Success && HasBalancedFullParens(text))
            {
                var prefix = localNum.Groups[1].Success ? localNum.Groups[1].Value : localNum.Groups[4].Value;
                var marker = localNum.Groups[2].Success ? localNum.Groups[2].Value : localNum.Groups[5].Value;
                var body = (localNum.Groups[3].Success ? localNum.Groups[3].Value : localNum.Groups[6].Value).Trim();
                if (body.Length > 0 && TryFindPrecedingMarker(blocks, i, marker, sectionBlockIndices, absorbedAts, isModern,
                    out var targetBlk, out var mStart, out var mEnd))
                {
                    var isMargin = prefix.Contains("旁", StringComparison.Ordinal);
                    var fnId = NextId();
                    var (lemma, cleanBody) = SplitLemma(body);
                    footnotes.Add(new FootnoteItem(
                        Id: fnId,
                        Kind: isMargin ? "margin" : "footnote",
                        Layer: isMargin ? "margin" : "footnote",
                        Tone: isMargin ? "dai" : "zhe",
                        Marker: marker,
                        DisplayMark: FormatDisplayMark(marker),
                        Label: isMargin ? (isModern ? "教材旁注" : "旁注") : "注释",
                        Badge: marker,
                        Lemma: lemma,
                        Body: cleanBody,
                        SourceBlockAt: blk.At,
                        TargetBlockAt: targetBlk!.At));
                    AddSpan(targetBlk.At, new TextSpan(mStart, mEnd, InlineMarkKind.Footnote, fnId, "num"));
                    absorbedAts.Add(blk.At);
                    continue;
                }
            }

            // 2c. 裸圆圈号局部脚注（如 `① 证明从略。…`），严格避开 ①②③ 编号列表与公式编号
            var bareNum = BareLocalFootnote().Match(text);
            if (bareNum.Success)
            {
                var marker = bareNum.Groups[1].Value;
                var body = bareNum.Groups[2].Value.Trim();
                if (body.Length > 0
                    && !LooksLikeNextSequentialItem(blocks, i, marker)
                    && TryFindPrecedingMarker(blocks, i, marker, sectionBlockIndices, absorbedAts, isModern,
                        out var targetBlk, out var mStart, out var mEnd, requireNotFormulaRef: true))
                {
                    var fnId = NextId();
                    var (lemma, cleanBody) = SplitLemma(body);
                    footnotes.Add(new FootnoteItem(
                        Id: fnId,
                        Kind: "footnote",
                        Layer: "footnote",
                        Tone: "zhe",
                        Marker: marker,
                        DisplayMark: FormatDisplayMark(marker),
                        Label: "注释",
                        Badge: marker,
                        Lemma: lemma,
                        Body: cleanBody,
                        SourceBlockAt: blk.At,
                        TargetBlockAt: targetBlk!.At));
                    AddSpan(targetBlk.At, new TextSpan(mStart, mEnd, InlineMarkKind.Footnote, fnId, "num"));
                    absorbedAts.Add(blk.At);
                    continue;
                }
            }
        }

        // === 第三步：独立与行内教材旁注 / 学习提示 / 编者注 ===
        for (var i = 0; i < blocks.Count; i++)
        {
            if (sectionBlockIndices.Contains(i)) continue;
            var blk = blocks[i];
            if (blk.At < 0 || absorbedAts.Contains(blk.At)) continue;
            if (blk is not (Paragraph or Note or Verse or Stanza or DramaCue or DramaLine)) continue;

            var text = Library.PlainText(blk);
            if (string.IsNullOrEmpty(text)) continue;

            // 3a. 整段独立的旁注 / 提示 / 注释（括号或纯文本开头）；非现代文体中显式带注家题签的「原注：」仍保留为古注段
            if (blk is Paragraph or Note or Stanza or DramaCue or DramaLine
                && (isModern || blk is not Note { Label.Length: > 0 })
                && TryParseStandaloneSideNote(text, isModern, out var kind, out var displayMark, out var label, out var badge, out var body))
            {
                // 若以冒号结尾且紧接块级公式或表格（如 05-5 例 7 半角公式旁注），保留原位展开以免孤立下段公式
                if ((body.EndsWith('：') || body.EndsWith(':'))
                    && i + 1 < blocks.Count
                    && (blocks[i + 1] is Table || (isModern && blocks[i + 1] is Paragraph np && MathSyntax.IsDisplayBlock(np.Text))))
                {
                    continue;
                }

                var target = FindAttachmentTarget(blocks, i, sectionBlockIndices, absorbedAts);
                var fnId = NextId();
                var tone = kind == "note" ? "zhe" : "dai";
                var layer = kind == "note" ? "footnote" : "margin";
                footnotes.Add(new FootnoteItem(
                    Id: fnId,
                    Kind: kind,
                    Layer: layer,
                    Tone: tone,
                    Marker: displayMark,
                    DisplayMark: displayMark,
                    Label: label,
                    Badge: badge,
                    Lemma: null,
                    Body: body,
                    SourceBlockAt: blk.At,
                    TargetBlockAt: target?.At ?? blk.At));
                absorbedAts.Add(blk.At);
                if (target is not null)
                    AttachTo(target.At, fnId);
                else
                    standaloneByAt[blk.At] = fnId;
                continue;
            }

            // 3b. 正文段内的行内括号注释（如 `……请说明理由。（提示：…$t$…）`）
            if (text.Contains('（'))
            {
                var maths = isModern ? MathSyntax.FindSpans(text) : [];
                var runeMap = BuildRuneMap(text);
                foreach (Match m in InlineSideNote().Matches(text))
                {
                    var startRune = runeMap.RuneAt(m.Index);
                    var endRune = runeMap.RuneAt(m.Index + m.Length);
                    // 允许公式完整落在括号内，但不能与某个公式区间交叉撕裂
                    if (maths.Any(ms => (ms.StartRune < startRune && ms.EndRune > startRune)
                        || (ms.StartRune < endRune && ms.EndRune > endRune)))
                        continue;

                    var rawTag = m.Groups[1].Value;
                    var numTag = m.Groups[2].Value.Trim();
                    var noteBody = m.Groups[3].Value.Trim();
                    if (noteBody.Length == 0) continue;

                    var (skind, sMark, sLabel, sBadge) = ClassifySideTag(rawTag, numTag, isModern);
                    var fnId = NextId();
                    var tone = skind == "note" ? "zhe" : "dai";
                    var layer = skind == "note" ? "footnote" : "margin";
                    footnotes.Add(new FootnoteItem(
                        Id: fnId,
                        Kind: skind,
                        Layer: layer,
                        Tone: tone,
                        Marker: sMark,
                        DisplayMark: sMark,
                        Label: sLabel,
                        Badge: sBadge,
                        Lemma: null,
                        Body: noteBody,
                        SourceBlockAt: -1,
                        TargetBlockAt: blk.At));
                    AddSpan(blk.At, new TextSpan(startRune, endRune, InlineMarkKind.Footnote, fnId, "side"));
                }
            }
        }

        if (footnotes.Count == 0)
            return TextbookFootnoteResult.Empty;

        var finalSpans = spansByAt.ToDictionary(
            kv => kv.Key,
            kv => (IReadOnlyList<TextSpan>)kv.Value.OrderBy(s => s.Start).ThenBy(s => s.End).ToList());
        var finalAttached = attachedByAt.ToDictionary(
            kv => kv.Key,
            kv => (IReadOnlyList<string>)kv.Value.ToList());

        return new TextbookFootnoteResult(finalSpans, footnotes, finalAttached, standaloneByAt, absorbedAts, sections);
    }

    /// <summary>独立成段的旁注、提示或带编号的脚注。</summary>
    internal static bool LooksLikeNote(string text) =>
        (LocalNumberedNote().IsMatch(text) && HasBalancedFullParens(text))
        || BareLocalFootnote().IsMatch(text)
        || TryParseStandaloneSideNote(text, isModern: true, out _, out _, out _, out _, out _);

    private static bool IsFootnoteHeading(string text)
    {
        var t = text.Trim();
        return t is "注释" or "註釋" or "注釋"
            or "课下注释" or "課下註釋" or "課下注釋"
            or "课文注释" or "課文註釋" or "課文注釋"
            or "注解" or "註解" or "词注" or "詞註" or "詞注"
            or "Notes" or "Footnotes";
    }

    private static string BlockBodyText(Block b) => b switch
    {
        Paragraph p => p.Text,
        Verse v => v.Text,
        Note n => n.Label + n.Text,
        Stanza st => Library.PlainText(st),
        DramaCue dc => dc.Text,
        DramaLine dl => Library.PlainText(dl),
        _ => "",
    };

    private static (string? Lemma, string Body) SplitLemma(string text)
    {
        var m = LemmaPrefix().Match(text);
        if (!m.Success) return (null, text);
        var lemma = m.Groups[1].Value.Trim();
        var body = m.Groups[2].Value.Trim();
        return lemma.Length > 0 && body.Length > 0 ? (lemma, body) : (null, text);
    }

    internal static string FormatDisplayMark(string marker)
    {
        if (string.IsNullOrEmpty(marker)) return "";
        if (marker.Length == 1)
        {
            var c = marker[0];
            if (c >= '\u2460' && c <= '\u2473') return (c - '\u2460' + 1).ToString();
            if (c >= '\u3251' && c <= '\u325F') return (c - '\u3251' + 21).ToString();
            if (c >= '\u32B1' && c <= '\u32BF') return (c - '\u32B1' + 36).ToString();
            if (c >= '\u2776' && c <= '\u277F') return (c - '\u2776' + 1).ToString();
        }
        if (marker.Length >= 3 && marker[0] == '[' && marker[^1] == ']')
            return marker[1..^1];
        return marker;
    }

    private static bool HasBalancedFullParens(string s)
    {
        if (!s.StartsWith('（')) return true;
        if (!s.EndsWith('）')) return false;
        var depth = 0;
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == '（') depth++;
            else if (s[i] == '）')
            {
                depth--;
                if (depth == 0 && i < s.Length - 1) return false;
                if (depth < 0) return false;
            }
        }
        return depth == 0;
    }

    private static bool TryAnchorStarHeading(
        IReadOnlyList<Block> blocks, int fromIndex, HashSet<int> sectionBlockIndices,
        out Heading? target, out int startRune, out int endRune)
    {
        target = null;
        startRune = endRune = 0;
        for (var k = fromIndex - 1; k >= 0; k--)
        {
            if (sectionBlockIndices.Contains(k)) continue;
            if (blocks[k] is not Heading h || h.At < 0) continue;
            var starIdx = h.Text.IndexOf('*');
            if (starIdx >= 0)
            {
                var map = BuildRuneMap(h.Text);
                target = h;
                startRune = map.RuneAt(starIdx);
                endRune = map.RuneAt(starIdx + 1);
                return true;
            }
            if (h.Level <= 2) break;
        }
        return false;
    }

    private static bool TryFindPrecedingMarker(
        IReadOnlyList<Block> blocks, int fromIndex, string marker,
        HashSet<int> sectionBlockIndices, HashSet<int> absorbedAts, bool isModern,
        out Block? target, out int startRune, out int endRune,
        bool requireNotFormulaRef = false)
    {
        target = null;
        startRune = endRune = 0;
        var scanned = 0;
        for (var k = fromIndex - 1; k >= 0 && scanned < 8; k--)
        {
            if (sectionBlockIndices.Contains(k)) continue;
            var blk = blocks[k];
            if (blk.At < 0 || absorbedAts.Contains(blk.At)) continue;
            if (blk is Heading h)
            {
                if (h.Level <= 2) break;
                continue;
            }
            if (blk is not (Paragraph or Note or Verse or Stanza or DramaCue or DramaLine)) continue;
            scanned++;
            if (isModern && blk is Paragraph p && MathSyntax.IsDisplayBlock(p.Text)) continue;

            var text = Library.PlainText(blk);
            var maths = isModern ? MathSyntax.FindSpans(text) : [];
            var map = BuildRuneMap(text);
            // 从后往前找最近的匹配，更贴近本条局部脚注
            for (var pos = text.LastIndexOf(marker, StringComparison.Ordinal); pos >= 0;
                pos = pos > 0 ? text.LastIndexOf(marker, pos - 1, StringComparison.Ordinal) : -1)
            {
                var sRune = map.RuneAt(pos);
                var eRune = map.RuneAt(pos + marker.Length);
                if (sRune == 0) continue;
                if (OverlapsMath(sRune, eRune, maths)) continue;
                if (requireNotFormulaRef && LooksLikeFormulaBackRef(text, pos)) continue;
                target = blk;
                startRune = sRune;
                endRune = eRune;
                return true;
            }
        }
        return false;
    }

    private static bool LooksLikeFormulaBackRef(string text, int pos)
    {
        if (pos <= 0) return false;
        var prev = text[pos - 1];
        if (prev is '式' or '题' or '題' or '第') return true;
        if (pos >= 2 && text[(pos - 2)..pos] is "命题" or "命題" or "方程" or "公式" or "条件" or "條件")
            return true;
        return false;
    }

    private static bool LooksLikeNextSequentialItem(IReadOnlyList<Block> blocks, int index, string marker)
    {
        if (marker.Length != 1) return false;
        var c = marker[0];
        if (c < '\u2460' || c >= '\u2473') return false;
        var nextChar = (char)(c + 1);
        for (var k = index + 1; k < Math.Min(blocks.Count, index + 4); k++)
        {
            if (blocks[k] is Heading) break;
            var t = BlockBodyText(blocks[k]);
            if (t.Length > 0 && t[0] == nextChar) return true;
        }
        return false;
    }

    private static bool TryParseStandaloneSideNote(
        string text, bool isModern, out string kind, out string displayMark, out string label, out string? badge, out string body)
    {
        kind = displayMark = label = body = "";
        badge = null;

        if (text.StartsWith('（'))
        {
            if (!HasBalancedFullParens(text)) return false;
            var m = StandaloneParenSideNote().Match(text);
            if (!m.Success) return false;
            var rawTag = m.Groups[1].Value;
            var numTag = m.Groups[2].Value.Trim();
            body = m.Groups[3].Value.Trim();
            if (body.Length == 0) return false;
            (kind, displayMark, label, badge) = ClassifySideTag(rawTag, numTag, isModern);
            return true;
        }

        var plain = StandalonePlainSideNote().Match(text);
        if (!plain.Success) return false;
        var pTag = plain.Groups[1].Value;
        var pNum = plain.Groups[2].Value.Trim();
        body = plain.Groups[3].Value.Trim();
        // 处理 `旁注：❶ 你能说说这一步变形的理由吗？` 中的前导实心圆圈号
        if (pNum.Length == 0 && body.Length > 1 && body[0] >= '\u2776' && body[0] <= '\u277F')
        {
            pNum = body[..1];
            body = body[1..].TrimStart();
        }
        if (body.Length == 0) return false;
        (kind, displayMark, label, badge) = ClassifySideTag(pTag, pNum, isModern);
        return true;
    }

    private static (string Kind, string DisplayMark, string Label, string? Badge) ClassifySideTag(string rawTag, string numTag, bool isModern)
    {
        var cleanNum = string.IsNullOrEmpty(numTag) ? null : numTag;
        if (rawTag.Contains("思考", StringComparison.Ordinal))
            return ("margin", "思考", isModern ? "教材旁注" : "旁注", cleanNum is null ? "思考" : $"思考 {cleanNum}");
        if (rawTag.Contains("旁", StringComparison.Ordinal))
            return ("margin", cleanNum is null ? "旁注" : $"旁注 {cleanNum}", isModern ? "教材旁注" : "旁注", cleanNum);
        if (rawTag.Contains("提示", StringComparison.Ordinal) || rawTag.Contains("贴士", StringComparison.Ordinal) || rawTag.Contains("貼士", StringComparison.Ordinal))
            return ("tip", "提示", "学习提示", cleanNum);
        if (rawTag.Contains("原", StringComparison.Ordinal))
            return ("note", cleanNum is null ? "原注" : $"原注 {cleanNum}", "原注", cleanNum);
        if (rawTag.Contains("译", StringComparison.Ordinal) || rawTag.Contains("譯", StringComparison.Ordinal))
            return ("note", cleanNum is null ? "译注" : $"译注 {cleanNum}", "译注", cleanNum);
        if (rawTag.Contains("编", StringComparison.Ordinal) || rawTag.Contains("編", StringComparison.Ordinal))
            return ("note", cleanNum is null ? "编者注" : $"编者注 {cleanNum}", "编者注", cleanNum);
        return ("note", cleanNum is null ? "注" : $"注 {cleanNum}", isModern ? "教材注释" : "注释", cleanNum);
    }

    private static Block? FindAttachmentTarget(
        IReadOnlyList<Block> blocks, int index, HashSet<int> sectionBlockIndices, HashSet<int> absorbedAts)
    {
        for (var k = index - 1; k >= 0; k--)
        {
            if (sectionBlockIndices.Contains(k)) return null;
            var prev = blocks[k];
            if (prev is Table or Illustration or CustomBlock or Figure or Case or Gloss or CommentaryGroup)
                return null;
            if (prev.At < 0 || absorbedAts.Contains(prev.At)) continue;
            if (prev is Paragraph or Verse or Note or Heading or Stanza or DramaCue or DramaLine)
                return prev;
            return null;
        }
        return null;
    }

    private static bool OverlapsMath(int startRune, int endRune, IReadOnlyList<MathSpan> maths)
    {
        foreach (var ms in maths)
            if (startRune < ms.EndRune && endRune > ms.StartRune) return true;
        return false;
    }

    private readonly struct RuneMap(int[]? offsets)
    {
        public int RuneAt(int utf16Index) => offsets is null ? utf16Index : Array.BinarySearch(offsets, utf16Index);
    }

    private static RuneMap BuildRuneMap(string text)
    {
        if (text.AsSpan().IndexOfAnyInRange('\uD800', '\uDFFF') < 0)
            return new RuneMap(null);
        var offsets = new int[text.EnumerateRunes().Count() + 1];
        var i = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            offsets[i + 1] = offsets[i] + rune.Utf16SequenceLength;
            i++;
        }
        return new RuneMap(offsets);
    }

    private const string CircledClass = @"\u2460-\u2473\u3251-\u325F\u32B1-\u32BF";
    private const string SolidClass = @"\u2776-\u277F";
    private const string MarkerPattern = $@"(?:[{CircledClass}{SolidClass}]|\[[1-9]\d{{0,2}}\])";
    private const string SideTagPattern = @"(?:思考（旁[注註]）|旁[注註]|旁批|[学學][习習]提示|小[贴貼]士|[温溫]馨提示|提示|原[注註]|[编編]者[注註]|[译譯][注註]|[注註])";

    [GeneratedRegex($@"^({MarkerPattern})(?:\s+|(?![{CircledClass}{SolidClass}\[]))(.+)$", RegexOptions.Singleline)]
    private static partial Regex NumberedDefLine();

    [GeneratedRegex(MarkerPattern)]
    private static partial Regex MarkerToken();

    [GeneratedRegex(@"^〔([^〕]+)〕\s*(.+)$", RegexOptions.Singleline)]
    private static partial Regex LemmaPrefix();

    [GeneratedRegex(@"^(?:（[注註][：:]\s*([标標]有\s*[“""]?\*[”""]?\s*的.+)）|[注註][：:]\s*([标標]有\s*[“""]?\*[”""]?\s*的.+))$", RegexOptions.Singleline)]
    private static partial Regex StarFootnoteBlock();

    [GeneratedRegex($@"^(?:（(旁[注註]|[注註])\s*([{CircledClass}{SolidClass}])\s*[：:]\s*(.+)）|(旁[注註]|[注註])\s*([{CircledClass}{SolidClass}])\s*[：:]\s*(.+))$", RegexOptions.Singleline)]
    private static partial Regex LocalNumberedNote();

    [GeneratedRegex($@"^([{CircledClass}])\s+(.+)$", RegexOptions.Singleline)]
    private static partial Regex BareLocalFootnote();

    [GeneratedRegex($@"^（({SideTagPattern})(?:\s*([{CircledClass}{SolidClass}]|\d+))?[：:]\s*(.+)）$", RegexOptions.Singleline)]
    private static partial Regex StandaloneParenSideNote();

    [GeneratedRegex($@"^({SideTagPattern})(?:\s*([{CircledClass}{SolidClass}]|\d+))?[：:]\s*(.+)$", RegexOptions.Singleline)]
    private static partial Regex StandalonePlainSideNote();

    [GeneratedRegex($@"（({SideTagPattern})(?:\s*([{CircledClass}{SolidClass}]|\d+))?[：:]\s*([^（）]+)）")]
    private static partial Regex InlineSideNote();
}
