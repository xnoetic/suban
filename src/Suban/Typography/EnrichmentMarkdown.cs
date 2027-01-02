using System.Text;
using System.Text.Encodings.Web;

namespace Suban;

/// <summary>
/// 白话释义（<see cref="Gloss"/>）与历代古注（<see cref="CommentaryGroup"/>）的安全行内 Markdown 渲染器。
/// 零第三方依赖、纯静态无状态、支持 NativeAOT，供 Razor 视图与纯 C# 片段渲染器共用，保证两侧输出逐字一致。
/// </summary>
public static class EnrichmentMarkdown
{
    private const int MaxDepth = 8;

    /// <summary>
    /// 渲染白话释义段落：支持加粗、斜体、删除线、行内代码、安全链接、反斜杠转义，并将行首无序列表标记规整为圆点。
    /// 所有普通文本与链接地址均经 <paramref name="encoder"/> 编码，阻断 XSS。
    /// </summary>
    public static string RenderGlossInline(string? text, HtmlEncoder encoder) =>
        RenderLines(text, encoder, allowSingleStar: true, allowUnderscore: true, bulletGlyph: "• ");

    /// <summary>
    /// 渲染历代古注条目：保守处理，支持加粗、删除线、行内代码、安全链接、反斜杠转义及行首 `- ` 列表条目规整；
    /// 刻意不将单星号或单下划线视作斜体，避免误伤古籍异体组字记号（如 [示*以]）。
    /// </summary>
    public static string RenderCommentaryInline(string? text, HtmlEncoder encoder) =>
        RenderLines(text, encoder, allowSingleStar: false, allowUnderscore: false, bulletGlyph: "· ");

    private static string RenderLines(
        string? text,
        HtmlEncoder encoder,
        bool allowSingleStar,
        bool allowUnderscore,
        string bulletGlyph)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var normalized = text.ReplaceLineEndings("\n");
        var lines = normalized.Split('\n');
        var sb = new StringBuilder(normalized.Length + 32);
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0) sb.Append('\n');
            var line = lines[i];
            if (TryStripBullet(line, allowSingleStar, out var body))
            {
                sb.Append(encoder.Encode(bulletGlyph));
                RenderSpan(body.AsSpan(), sb, encoder, allowSingleStar, allowUnderscore, allowLinks: true, depth: 0);
            }
            else
            {
                RenderSpan(line.AsSpan(), sb, encoder, allowSingleStar, allowUnderscore, allowLinks: true, depth: 0);
            }
        }
        return sb.ToString();
    }

    private static bool TryStripBullet(string line, bool allowStarAndPlus, out string body)
    {
        var i = 0;
        while (i < line.Length && line[i] == ' ') i++;
        if (i + 2 <= line.Length && line[i + 1] == ' ')
        {
            var mark = line[i];
            var isMarker = mark == '-' || (allowStarAndPlus && (mark == '*' || mark == '+'));
            if (isMarker)
            {
                var rest = line[(i + 2)..];
                if (rest.Length > 0 && !IsRuleRemainder(mark, rest))
                {
                    body = rest;
                    return true;
                }
            }
        }
        body = line;
        return false;
    }

    private static bool IsRuleRemainder(char mark, string rest)
    {
        var count = 1;
        foreach (var ch in rest)
        {
            if (ch == mark) count++;
            else if (ch is not (' ' or '\t')) return false;
        }
        return count >= 3;
    }

    private static void RenderSpan(
        ReadOnlySpan<char> src,
        StringBuilder sb,
        HtmlEncoder encoder,
        bool allowSingleStar,
        bool allowUnderscore,
        bool allowLinks,
        int depth)
    {
        if (depth >= MaxDepth)
        {
            sb.Append(encoder.Encode(src.ToString()));
            return;
        }

        var i = 0;
        var plainStart = 0;

        static void FlushPlain(ReadOnlySpan<char> s, int start, int end, StringBuilder dst, HtmlEncoder enc)
        {
            if (end > start)
                dst.Append(enc.Encode(s[start..end].ToString()));
        }

        while (i < src.Length)
        {
            var c = src[i];

            // 1. Backslash escape
            if (c == '\\' && i + 1 < src.Length && IsEscapable(src[i + 1]))
            {
                FlushPlain(src, plainStart, i, sb, encoder);
                sb.Append(encoder.Encode(src[(i + 1)..(i + 2)].ToString()));
                i += 2;
                plainStart = i;
                continue;
            }

            // 2. Inline code (`...` or ``...``)
            if (c == '`')
            {
                var ticks = CountRun(src, i, '`');
                var close = FindClosingTicks(src, i + ticks, ticks);
                if (close >= 0)
                {
                    FlushPlain(src, plainStart, i, sb, encoder);
                    var content = src[(i + ticks)..close];
                    if (content.Length >= 2 && content[0] == ' ' && content[^1] == ' ' && !IsAllSpaces(content))
                        content = content[1..^1];
                    sb.Append("<code>").Append(encoder.Encode(content.ToString())).Append("</code>");
                    i = close + ticks;
                    plainStart = i;
                    continue;
                }
            }

            // 3. Image ![alt](href) -> degrade to rendered alt text (no raw syntax)
            if (c == '!' && i + 1 < src.Length && src[i + 1] == '[')
            {
                if (TryParseLink(src, i + 1, out var alt, out _, out var afterImg))
                {
                    FlushPlain(src, plainStart, i, sb, encoder);
                    RenderSpan(alt, sb, encoder, allowSingleStar, allowUnderscore, allowLinks: false, depth + 1);
                    i = afterImg;
                    plainStart = i;
                    continue;
                }
            }

            // 4. Link [label](href)
            if (allowLinks && c == '[')
            {
                if (TryParseLink(src, i, out var label, out var hrefSpan, out var afterLink))
                {
                    FlushPlain(src, plainStart, i, sb, encoder);
                    var href = hrefSpan.Trim().ToString();
                    if (IsSafeHref(href))
                    {
                        sb.Append("<a href=\"").Append(encoder.Encode(href)).Append('"');
                        if (href.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                            || href.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                            sb.Append(" rel=\"noopener noreferrer\"");
                        sb.Append('>');
                        RenderSpan(label, sb, encoder, allowSingleStar, allowUnderscore, allowLinks: false, depth + 1);
                        sb.Append("</a>");
                    }
                    else
                    {
                        RenderSpan(label, sb, encoder, allowSingleStar, allowUnderscore, allowLinks: false, depth + 1);
                    }
                    i = afterLink;
                    plainStart = i;
                    continue;
                }
            }

            // 5. Bold+Italic ***...*** (gloss only)
            if (allowSingleStar && c == '*' && i + 2 < src.Length && src[i + 1] == '*' && src[i + 2] == '*')
            {
                var close = FindDelim(src, i + 3, "***");
                if (close > i + 3)
                {
                    FlushPlain(src, plainStart, i, sb, encoder);
                    sb.Append("<strong><em>");
                    RenderSpan(src[(i + 3)..close], sb, encoder, allowSingleStar, allowUnderscore, allowLinks, depth + 1);
                    sb.Append("</em></strong>");
                    i = close + 3;
                    plainStart = i;
                    continue;
                }
            }

            // 6. Bold **...**
            if (c == '*' && i + 1 < src.Length && src[i + 1] == '*')
            {
                var close = FindDelim(src, i + 2, "**");
                if (close > i + 2)
                {
                    FlushPlain(src, plainStart, i, sb, encoder);
                    sb.Append("<strong>");
                    RenderSpan(src[(i + 2)..close], sb, encoder, allowSingleStar, allowUnderscore, allowLinks, depth + 1);
                    sb.Append("</strong>");
                    i = close + 2;
                    plainStart = i;
                    continue;
                }
            }

            // 7. Bold __...__ (gloss only, word-boundary guarded)
            if (allowUnderscore && c == '_' && i + 1 < src.Length && src[i + 1] == '_'
                && (i == 0 || !IsAsciiWord(src[i - 1])))
            {
                var close = FindWordGuardedDelim(src, i + 2, "__");
                if (close > i + 2)
                {
                    FlushPlain(src, plainStart, i, sb, encoder);
                    sb.Append("<strong>");
                    RenderSpan(src[(i + 2)..close], sb, encoder, allowSingleStar, allowUnderscore, allowLinks, depth + 1);
                    sb.Append("</strong>");
                    i = close + 2;
                    plainStart = i;
                    continue;
                }
            }

            // 8. Strikethrough ~~...~~
            if (c == '~' && i + 1 < src.Length && src[i + 1] == '~')
            {
                var close = FindDelim(src, i + 2, "~~");
                if (close > i + 2)
                {
                    FlushPlain(src, plainStart, i, sb, encoder);
                    sb.Append("<del>");
                    RenderSpan(src[(i + 2)..close], sb, encoder, allowSingleStar, allowUnderscore, allowLinks, depth + 1);
                    sb.Append("</del>");
                    i = close + 2;
                    plainStart = i;
                    continue;
                }
            }

            // 9. Italic *...* (gloss only)
            if (allowSingleStar && c == '*' && (i + 1 < src.Length && src[i + 1] != '*'))
            {
                var close = FindSingleStar(src, i + 1);
                if (close > i + 1)
                {
                    FlushPlain(src, plainStart, i, sb, encoder);
                    sb.Append("<em>");
                    RenderSpan(src[(i + 1)..close], sb, encoder, allowSingleStar, allowUnderscore, allowLinks, depth + 1);
                    sb.Append("</em>");
                    i = close + 1;
                    plainStart = i;
                    continue;
                }
            }

            // 10. Italic _..._ (gloss only, word-boundary guarded)
            if (allowUnderscore && c == '_' && (i == 0 || !IsAsciiWord(src[i - 1]))
                && i + 1 < src.Length && src[i + 1] != '_')
            {
                var close = FindWordGuardedDelim(src, i + 1, "_");
                if (close > i + 1)
                {
                    FlushPlain(src, plainStart, i, sb, encoder);
                    sb.Append("<em>");
                    RenderSpan(src[(i + 1)..close], sb, encoder, allowSingleStar, allowUnderscore, allowLinks, depth + 1);
                    sb.Append("</em>");
                    i = close + 1;
                    plainStart = i;
                    continue;
                }
            }

            i++;
        }

        FlushPlain(src, plainStart, src.Length, sb, encoder);
    }

    private static bool IsEscapable(char c) =>
        c is '\\' or '*' or '_' or '`' or '[' or ']' or '(' or ')' or '~' or '#' or '>' or '-' or '+' or '|' or '!';

    private static bool IsAsciiWord(char c) =>
        (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_';

    private static bool IsAllSpaces(ReadOnlySpan<char> s)
    {
        foreach (var ch in s)
            if (ch != ' ') return false;
        return true;
    }

    private static int CountRun(ReadOnlySpan<char> src, int start, char ch)
    {
        var n = 0;
        while (start + n < src.Length && src[start + n] == ch) n++;
        return n;
    }

    private static int FindClosingTicks(ReadOnlySpan<char> src, int start, int ticks)
    {
        var i = start;
        while (i < src.Length)
        {
            if (src[i] == '`')
            {
                var run = CountRun(src, i, '`');
                if (run == ticks) return i;
                i += run;
                continue;
            }
            i++;
        }
        return -1;
    }

    private static int FindDelim(ReadOnlySpan<char> src, int start, string delim)
    {
        if (start >= src.Length || char.IsWhiteSpace(src[start])) return -1;
        var len = delim.Length;
        for (var i = start; i + len <= src.Length; i++)
        {
            if (src[i] == '\\') { i++; continue; }
            if (src[i] == '`')
            {
                var ticks = CountRun(src, i, '`');
                var close = FindClosingTicks(src, i + ticks, ticks);
                if (close >= 0) { i = close + ticks - 1; continue; }
            }
            if (src[i..(i + len)].SequenceEqual(delim.AsSpan()) && !char.IsWhiteSpace(src[i - 1]))
                return i;
        }
        return -1;
    }

    private static int FindSingleStar(ReadOnlySpan<char> src, int start)
    {
        if (start >= src.Length || char.IsWhiteSpace(src[start])) return -1;
        for (var i = start; i < src.Length; i++)
        {
            if (src[i] == '\\') { i++; continue; }
            if (src[i] == '`')
            {
                var ticks = CountRun(src, i, '`');
                var close = FindClosingTicks(src, i + ticks, ticks);
                if (close >= 0) { i = close + ticks - 1; continue; }
            }
            if (src[i] == '*')
            {
                if (i + 1 < src.Length && src[i + 1] == '*') { i++; continue; }
                if (!char.IsWhiteSpace(src[i - 1])) return i;
            }
        }
        return -1;
    }

    private static int FindWordGuardedDelim(ReadOnlySpan<char> src, int start, string delim)
    {
        if (start >= src.Length || char.IsWhiteSpace(src[start])) return -1;
        var len = delim.Length;
        for (var i = start; i + len <= src.Length; i++)
        {
            if (src[i] == '\\') { i++; continue; }
            if (src[i] == '`')
            {
                var ticks = CountRun(src, i, '`');
                var close = FindClosingTicks(src, i + ticks, ticks);
                if (close >= 0) { i = close + ticks - 1; continue; }
            }
            if (src[i..(i + len)].SequenceEqual(delim.AsSpan())
                && !char.IsWhiteSpace(src[i - 1])
                && (i + len >= src.Length || !IsAsciiWord(src[i + len])))
                return i;
        }
        return -1;
    }

    private static bool TryParseLink(
        ReadOnlySpan<char> src,
        int openBracket,
        out ReadOnlySpan<char> label,
        out ReadOnlySpan<char> href,
        out int after)
    {
        label = default;
        href = default;
        after = openBracket;
        var depth = 0;
        var closeBracket = -1;
        for (var i = openBracket; i < src.Length; i++)
        {
            if (src[i] == '\\') { i++; continue; }
            if (src[i] == '[') depth++;
            else if (src[i] == ']')
            {
                depth--;
                if (depth == 0) { closeBracket = i; break; }
            }
        }
        if (closeBracket < 0 || closeBracket + 1 >= src.Length || src[closeBracket + 1] != '(')
            return false;

        var parenDepth = 0;
        var closeParen = -1;
        for (var i = closeBracket + 2; i < src.Length; i++)
        {
            var ch = src[i];
            if (ch == '\\') { i++; continue; }
            if (ch == '(') parenDepth++;
            else if (ch == ')')
            {
                if (parenDepth == 0) { closeParen = i; break; }
                parenDepth--;
            }
        }
        if (closeParen < 0) return false;

        label = src[(openBracket + 1)..closeBracket];
        href = src[(closeBracket + 2)..closeParen];
        after = closeParen + 1;
        return true;
    }

    private static bool IsSafeHref(string href)
    {
        if (href.Length == 0) return false;
        if (href.StartsWith("//", StringComparison.Ordinal)) return false;
        return href.StartsWith('/')
            || href.StartsWith('#')
            || href.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || href.StartsWith("http://", StringComparison.OrdinalIgnoreCase);
    }
}
