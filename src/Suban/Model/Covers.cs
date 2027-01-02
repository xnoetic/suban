using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Suban;

/// <summary>一部书的封面配置与 SVG 代码。全部存在 Supabase 的 dengxia_books 表里。</summary>
public sealed record BookCover(string Paper, string Ink, int[] Cut, string Svg, string Hash)
{
    // 宿主热刷新时书会一直用着，万一算到一半内存不够，不能把那次的错也记住，下次用到再算。
#if !SUBAN_CORE
    private readonly Lazy<PreCompressed> _packed = new(() => PreCompressed.From(Svg, CompressionLevel.Optimal), LazyThreadSafetyMode.PublicationOnly);
    public PreCompressed Packed => _packed.Value;
#endif
    private readonly Lazy<string> _dataUri = new(() => Covers.EncodeDataUri(Svg), LazyThreadSafetyMode.PublicationOnly);

    public string DataUri => _dataUri.Value;
}

#if !SUBAN_CORE
/// <summary>一整架可见书目的合并封面样式表，将上百次封面 SVG 请求合并为 1 次 Brotli 预压缩强缓存请求。</summary>
public sealed class CoverSheet
{
    public PreCompressed Data { get; }
    public string Hash => Data.Hash[..12];
    public string Url => $"/covers/sheet.css?v={Hash}";

    public CoverSheet(IReadOnlyDictionary<string, BookCover> covers)
    {
        var sb = new StringBuilder(covers.Count * 1024);
        foreach (var (id, cover) in covers.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            sb.Append(".cover[data-c=\"").Append(id).Append("\"]{--art:url(\"").Append(cover.DataUri).Append("\")}\n");
        Data = PreCompressed.From(sb.ToString(), CompressionLevel.Optimal);
    }
}
#endif

/// <summary>每部书的封面：底色、字色、书名怎样分行，以及由代码生成的 SVG 图案。</summary>
public static partial class Covers
{
    public sealed record WorkPalette(string Id, string Name, string Paper, string Ink);

    /// <summary>读者书稿可选的六组封面配色。不选用第一组。</summary>
    public static readonly IReadOnlyList<WorkPalette> WorkPalettes =
    [
        new("xuan", "素宣", "oklch(0.92 0.015 88)", "oklch(0.24 0.012 60)"),
        new("dai", "花青", "oklch(0.34 0.055 245)", "oklch(0.95 0.012 95)"),
        new("song", "松烟", "oklch(0.32 0.048 168)", "oklch(0.95 0.012 95)"),
        new("zhe", "熟赭", "oklch(0.42 0.075 56)", "oklch(0.96 0.014 90)"),
        new("zhu", "暗朱", "oklch(0.38 0.095 28)", "oklch(0.96 0.014 90)"),
        new("mo", "玄墨", "oklch(0.26 0.015 240)", "oklch(0.93 0.012 90)"),
    ];

    /// <summary>书稿封面固定素纹：仅细框与角线，不收外部 SVG。</summary>
    private const string WorkPlainSvg =
        "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 200 280\" fill=\"none\">" +
        "<rect x=\"14\" y=\"14\" width=\"172\" height=\"252\" stroke=\"currentColor\" stroke-opacity=\"0.22\" stroke-width=\"1\"/>" +
        "<rect x=\"18\" y=\"18\" width=\"164\" height=\"244\" stroke=\"currentColor\" stroke-opacity=\"0.12\" stroke-width=\"0.75\"/>" +
        "<path d=\"M18 34h16M166 34h16M18 246h16M166 246h16\" stroke=\"currentColor\" stroke-opacity=\"0.24\" stroke-width=\"0.9\"/>" +
        "</svg>";

    public static WorkPalette PaletteOf(string? id) =>
        WorkPalettes.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) ?? WorkPalettes[0];

    public static bool HasPalette(string? id) =>
        !string.IsNullOrEmpty(id) && WorkPalettes.Any(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>按字数自动算书稿书名的封面分行位置（按 UTF-16 索引且不拆代理对）。</summary>
    public static int[] AutoCut(string title)
    {
        var offsets = new List<int>();
        var pos = 0;
        foreach (var r in title.EnumerateRunes())
        {
            pos += r.Utf16SequenceLength;
            offsets.Add(pos);
        }
        var n = offsets.Count;
        if (n <= 4) return [title.Length];
        if (n <= 8) return [offsets[(n + 1) / 2 - 1], title.Length];
        var perLine = n <= 12 ? 4 : n <= 18 ? 6 : 7;
        var cuts = new List<int>();
        for (var i = perLine; i < n; i += perLine)
            cuts.Add(offsets[i - 1]);
        cuts.Add(title.Length);
        return [.. cuts];
    }

    public static BookCover ForWork(string workId, string title, string? paletteId)
    {
        var p = PaletteOf(paletteId);
        return Create(workId, p.Paper, p.Ink, AutoCut(title), WorkPlainSvg);
    }

    public static BookCover Create(string id, string paper, string ink, int[] cut, string svg)
    {
        if (string.IsNullOrWhiteSpace(paper) || string.IsNullOrWhiteSpace(ink))
            throw new InvalidDataException($"《{id}》封面缺少底色或字色。");
        if (cut.Length == 0)
            throw new InvalidDataException($"《{id}》封面缺少书名分行位置。");
        var clean = svg.Trim();
        if (!clean.StartsWith("<svg", StringComparison.Ordinal) || !clean.Contains("viewBox=\"0 0 200 280\"", StringComparison.Ordinal))
            throw new InvalidDataException($"《{id}》封面 SVG 须以 <svg 开头且画布为 viewBox=\"0 0 200 280\"。");
        if (UnsafeSvg().IsMatch(clean))
            throw new InvalidDataException($"《{id}》封面 SVG 含有不允许的标签或脚本属性。");
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(clean)))[..12];
        return new(paper, ink, cut, clean, hash);
    }

    public static string Paper(Book b) => b.Cover.Paper;
    public static string Ink(Book b) => b.Cover.Ink;

    public static IEnumerable<string> Lines(Book b)
    {
        var from = 0;
        foreach (var cut in b.Cover.Cut.Append(b.Title.Length).Where(c => c <= b.Title.Length).Distinct())
        {
            yield return b.Title[from..cut];
            from = cut;
        }
    }

    /// <summary>厚薄照全书字数。单位由用的地方定。</summary>
    public static string Thick(Book b) =>
        (1 + 3.4 * Math.Sqrt(b.Length / 470_000.0)).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

    public static string Style(Book b, bool useSheet = false) => useSheet
        ? $"--cover:{b.Cover.Paper};--on:{b.Cover.Ink};--t:{Thick(b)}"
        : $"--cover:{b.Cover.Paper};--on:{b.Cover.Ink};--t:{Thick(b)};--art:url(/covers/{b.Id}.svg?v={b.Cover.Hash})";

    /// <summary>将少量首屏可见书目的封面 SVG 样式直接内联到页面 &lt;style&gt;，实现 0 额外 RTT 出图（超长 SVG 留给合并样式表避免撑大首包 HTML）。</summary>
    public static string InlineCss(IEnumerable<Book> books, int maxSvgLength = 6144)
    {
        var sb = new StringBuilder();
        foreach (var b in books)
        {
            if (b.Cover.Svg.Length > maxSvgLength) continue;
            sb.Append(".cover[data-c=\"").Append(b.Id).Append("\"]{--art:url(\"").Append(b.Cover.DataUri).Append("\")}");
        }
        return sb.ToString();
    }

    internal static string EncodeDataUri(string svg)
    {
        var stripped = XmlComment().Replace(svg, "");
        var compact = MultiSpace().Replace(stripped, " ").Replace("> <", "><").Trim();
        var sb = new StringBuilder("data:image/svg+xml;charset=utf-8,", compact.Length + 64);
        foreach (var ch in compact)
        {
            switch (ch)
            {
                case '%': sb.Append("%25"); break;
                case '#': sb.Append("%23"); break;
                case '"': sb.Append("%22"); break;
                case '<': sb.Append("%3C"); break;
                case '>': sb.Append("%3E"); break;
                case '\r':
                case '\n':
                case '\t': sb.Append(' '); break;
                default: sb.Append(ch); break;
            }
        }
        return sb.ToString();
    }

#if !SUBAN_CORE
    /// <summary>向 HTTP 响应写入单张封面 SVG（含强 ETag、Accept-Encoding 预压缩与分组缓存隔离）。</summary>
    public static async Task WriteCoverAsync(HttpContext context, BookCover cover, bool held)
    {
        var etag = $"\"{cover.Hash}\"";
        var cacheControl = CacheRules.Of(context.Request, cover.Hash, held);
        context.Response.Headers.ETag = etag;
        context.Response.Headers.CacheControl = cacheControl;
        PreCompressed.AppendVary(context.Response.Headers, "Accept-Encoding");
        if (PreCompressed.MatchesETag(context.Request.Headers.IfNoneMatch, etag))
        {
            context.Response.StatusCode = StatusCodes.Status304NotModified;
            return;
        }
        var (payload, encoding) = cover.Packed.SelectPayload(context.Request.Headers.AcceptEncoding);
        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.ContentType = "image/svg+xml; charset=utf-8";
        if (encoding is not null)
            context.Response.Headers.ContentEncoding = encoding;
        context.Response.ContentLength = payload.Length;
        if (!HttpMethods.IsHead(context.Request.Method))
            await context.Response.Body.WriteAsync(payload, context.RequestAborted);
    }
#endif

    [GeneratedRegex(@"<\s*(script|foreignObject|iframe|object|embed|image|style)\b|\bon[a-z]+\s*=|javascript:", RegexOptions.IgnoreCase)]
    private static partial Regex UnsafeSvg();

    [GeneratedRegex(@"<!--[\s\S]*?-->")]
    private static partial Regex XmlComment();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex MultiSpace();
}
