using System.Text;
using System.Text.Encodings.Web;

namespace Suban;

/// <summary>
/// 数学与化学公式切片（行内 $...$ 与块级 $$...$$）。
/// 所有坐标均按 Unicode 标量值（Rune）计算，保证与 Library.PlainText 和划线字位严格零偏移。
/// </summary>
public readonly record struct MathSpan(int StartRune, int EndRune, string Tex, bool Display);

public static class MathSyntax
{
    public static bool HasMath(string? text) =>
        !string.IsNullOrEmpty(text) && text.Contains('$', StringComparison.Ordinal) && FindSpans(text).Count > 0;

    /// <summary>扫描字符串中成对的 $$...$$（块级）与 $...$（行内）公式区间，跳过转义 \$ 与货币用法（如 $5）。</summary>
    public static IReadOnlyList<MathSpan> FindSpans(string text)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains('$', StringComparison.Ordinal))
            return [];

        List<MathSpan>? spans = null;
        var i = 0;
        var runePos = 0;
        var n = text.Length;

        static int AdvanceRunes(string s, int from, int to)
        {
            var count = 0;
            for (var k = from; k < to; k++)
            {
                if (char.IsHighSurrogate(s[k]) && k + 1 < to && char.IsLowSurrogate(s[k + 1])) k++;
                count++;
            }
            return count;
        }

        while (i < n)
        {
            var ch = text[i];
            if (ch == '\\' && i + 1 < n && text[i + 1] == '$')
            {
                i += 2;
                runePos += 2;
                continue;
            }
            if (ch != '$')
            {
                if (char.IsHighSurrogate(ch) && i + 1 < n && char.IsLowSurrogate(text[i + 1])) i += 2;
                else i++;
                runePos++;
                continue;
            }

            // 块级公式 $$...$$（允许内部换行，例如分段函数与方程组）
            if (i + 1 < n && text[i + 1] == '$')
            {
                var close = FindClosingDouble(text, i + 2);
                if (close > i + 2)
                {
                    var inner = text[(i + 2)..close].Trim();
                    if (inner.Length > 0)
                    {
                        var endIdx = close + 2;
                        var lenRunes = AdvanceRunes(text, i, endIdx);
                        (spans ??= []).Add(new(runePos, runePos + lenRunes, inner, Display: true));
                        i = endIdx;
                        runePos += lenRunes;
                        continue;
                    }
                }
                i += 2;
                runePos += 2;
                continue;
            }

            // 行内公式 $...$（单行、首尾不紧贴空白，避免误把金额 $5 当公式）
            var end = FindClosingSingle(text, i + 1);
            if (end > i + 1)
            {
                var inner = text[(i + 1)..end];
                if (!char.IsWhiteSpace(inner[0]) && !char.IsWhiteSpace(inner[^1]) && LooksLikeMath(inner))
                {
                    var endIdx = end + 1;
                    var lenRunes = AdvanceRunes(text, i, endIdx);
                    (spans ??= []).Add(new(runePos, runePos + lenRunes, inner, Display: false));
                    i = endIdx;
                    runePos += lenRunes;
                    continue;
                }
            }

            i++;
            runePos++;
        }

        return spans ?? (IReadOnlyList<MathSpan>)[];
    }

    /// <summary>一整段仅为单个块级公式 $$...$$（末尾可紧跟中文标点或圆圈编号）。</summary>
    public static bool IsDisplayBlock(string text)
    {
        if (string.IsNullOrEmpty(text) || !text.StartsWith("$$", StringComparison.Ordinal))
            return false;
        var spans = FindSpans(text);
        if (spans.Count != 1 || !spans[0].Display || spans[0].StartRune != 0)
            return false;
        var total = text.EnumerateRunes().Count();
        if (spans[0].EndRune == total) return true;
        // 允许块级公式末尾紧跟标点、空白或式号（如 $$x^2=1$$。 或 $$x^2=1$$。　①）
        var tail = text[(text.LastIndexOf("$$", StringComparison.Ordinal) + 2)..].Trim();
        return tail.Length <= 6 && tail.All(c => char.IsWhiteSpace(c)
            || c is '。' or '，' or '；' or '：' or '？' or '！' or '.' or ',' or ';' or '（' or '）' or '(' or ')'
            || (c >= '0' && c <= '9')
            || (c >= '\u2460' && c <= '\u2473')
            || (c >= '\u3251' && c <= '\u325F')
            || (c >= '\u32B1' && c <= '\u32BF'));
    }

    /// <summary>用于标题、目录与普通文案的零偏移公式包裹，无公式时直接编码。</summary>
    public static string RenderInline(string text, HtmlEncoder encoder)
    {
        var spans = FindSpans(text);
        if (spans.Count == 0) return encoder.Encode(text);

        var offsets = new int[text.EnumerateRunes().Count() + 1];
        var idx = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            offsets[idx + 1] = offsets[idx] + rune.Utf16SequenceLength;
            idx++;
        }

        var sb = new StringBuilder(text.Length * 2);
        var pos = 0;
        foreach (var sp in spans)
        {
            if (sp.StartRune > pos)
                sb.Append(encoder.Encode(text[offsets[pos]..offsets[sp.StartRune]]));
            var raw = text[offsets[sp.StartRune]..offsets[sp.EndRune]];
            AppendMathHtml(sb, raw, sp.Tex, sp.Display, encoder);
            pos = sp.EndRune;
        }
        if (pos < offsets.Length - 1)
            sb.Append(encoder.Encode(text[offsets[pos]..]));
        return sb.ToString();
    }

    public static void AppendMathHtml(StringBuilder sb, string rawWithDelimiters, string tex, bool display, HtmlEncoder encoder)
    {
        sb.Append(display ? "<span class=\"math math-display\" data-tex=\"" : "<span class=\"math math-inline\" data-tex=\"")
            .Append(encoder.Encode(tex))
            .Append("\"><span class=\"math-raw\">")
            .Append(encoder.Encode(rawWithDelimiters).Replace("&#xA;", "\n"))
            .Append("</span><span class=\"math-render\" data-ui=\"1\" aria-hidden=\"true\"></span></span>");
    }

    private static int FindClosingDouble(string text, int start)
    {
        for (var i = start; i + 1 < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length) { i++; continue; }
            if (text[i] == '$' && text[i + 1] == '$') return i;
        }
        return -1;
    }

    private static int FindClosingSingle(string text, int start)
    {
        for (var i = start; i < text.Length; i++)
        {
            var c = text[i];
            if (c is '\n' or '\r') return -1;
            if (c == '\\' && i + 1 < text.Length) { i++; continue; }
            if (c == '$')
            {
                if (i + 1 < text.Length && text[i + 1] == '$') return -1;
                return i;
            }
        }
        return -1;
    }

    /// <summary>过滤明显的非公式币值片段（例如两个美元价格夹着一大段中文），正常数学符号与字母直接放行。</summary>
    private static bool LooksLikeMath(string inner)
    {
        if (inner.Length > 320) return false;
        // 如果以数字开头且紧跟空格加中文（如 "50 元和 100"），按普通文本放过
        if (char.IsAsciiDigit(inner[0]) && inner.Any(c => c >= 0x4E00 && c <= 0x9FFF) && !inner.Contains('\\'))
            return false;
        return true;
    }
}
