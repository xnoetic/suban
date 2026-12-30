using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;

namespace Suban;

/// <summary>
/// 面向内联 &lt;script type="application/json"&gt; 的安全紧凑 JSON 编码器：
/// 直接输出 UTF-8 汉字（比 JavaScriptEncoder.Default 的 \uXXXX 省约一半体积），
/// 同时由 JavaScriptEncoder 照常转义 &lt;、&gt;、&amp;、'、" 等防脚本注入字符。
/// </summary>
public static class SafeJson
{
    public static readonly JavaScriptEncoder Encoder = JavaScriptEncoder.Create(UnicodeRanges.All);

    public static readonly JsonSerializerOptions Options = new()
    {
        Encoder = Encoder,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public static readonly JsonSerializerOptions WebOptions = new(JsonSerializerDefaults.Web)
    {
        Encoder = Encoder,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);

    public static string SerializeWeb<T>(T value) => JsonSerializer.Serialize(value, WebOptions);
}

/// <summary>
/// 预压缩好的 HTTP 载荷（原文、Gzip 与 Brotli + 强 ETag），用于热路径零重压缩直出。
/// </summary>
public sealed class PreCompressed
{
    public byte[] Raw { get; }
    public byte[] Gzip { get; }
    public byte[] Brotli { get; }
    public string Hash { get; }
    public string ETag { get; }

    private PreCompressed(byte[] raw, byte[] gzip, byte[] brotli, string hash)
    {
        Raw = raw;
        Gzip = gzip;
        Brotli = brotli;
        Hash = hash;
        ETag = $"\"{hash}\"";
    }

    public static PreCompressed From(string text, CompressionLevel level = CompressionLevel.Optimal) =>
        From(Encoding.UTF8.GetBytes(text), level);

    public static PreCompressed From(byte[] raw, CompressionLevel level = CompressionLevel.Optimal)
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(raw))[..16];
        var gzip = CompressGzip(raw, level);
        var brotli = CompressBrotli(raw, level);
        return new(raw, gzip, brotli, hash);
    }

    public long TotalBytes => Raw.LongLength + Gzip.LongLength + Brotli.LongLength;

    public async Task WriteTo(HttpContext context, string contentType, string cacheControl, bool varyAcceptEncoding = true)
    {
        var headers = context.Response.Headers;
        headers.ETag = ETag;
        headers.CacheControl = cacheControl;
        if (varyAcceptEncoding)
            AppendVary(headers, "Accept-Encoding");

        if (MatchesETag(context.Request.Headers.IfNoneMatch, ETag))
        {
            context.Response.StatusCode = StatusCodes.Status304NotModified;
            return;
        }

        var (payload, encoding) = SelectPayload(context.Request.Headers.AcceptEncoding);
        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.ContentType = contentType;
        if (encoding is not null)
            headers.ContentEncoding = encoding;
        context.Response.ContentLength = payload.Length;

        if (HttpMethods.IsHead(context.Request.Method))
            return;

        await context.Response.Body.WriteAsync(payload, context.RequestAborted);
    }

    public (byte[] Payload, string? Encoding) SelectPayload(Microsoft.Extensions.Primitives.StringValues acceptEncoding)
    {
        if (Raw.Length >= 256)
        {
            var accept = acceptEncoding.ToString();
            if (Accepts(accept, "br") && Brotli.Length < Raw.Length)
                return (Brotli, "br");
            if (Accepts(accept, "gzip") && Gzip.Length < Raw.Length)
                return (Gzip, "gzip");
        }
        return (Raw, null);
    }

    /// <summary>
    /// 按请求的 Accept-Encoding 临时压缩一份载荷（仅算选中的一种编码，不计算 ETag），
    /// 供未进缓存的动态 HTML 缓冲后整包下发精确 Content-Length。
    /// </summary>
    public static (byte[] Payload, string? Encoding) CompressFor(
        byte[] raw,
        Microsoft.Extensions.Primitives.StringValues acceptEncoding,
        CompressionLevel level = CompressionLevel.Optimal)
    {
        if (raw.Length >= 256)
        {
            var accept = acceptEncoding.ToString();
            if (Accepts(accept, "br"))
            {
                var br = CompressBrotli(raw, level);
                if (br.Length < raw.Length)
                    return (br, "br");
            }
            else if (Accepts(accept, "gzip"))
            {
                var gz = CompressGzip(raw, level);
                if (gz.Length < raw.Length)
                    return (gz, "gzip");
            }
        }
        return (raw, null);
    }

    public static async Task WriteDynamic(
        HttpContext context,
        byte[] raw,
        CompressionLevel level = CompressionLevel.Optimal)
    {
        var headers = context.Response.Headers;
        AppendVary(headers, "Accept-Encoding");

        var (payload, encoding) = CompressFor(raw, context.Request.Headers.AcceptEncoding, level);
        if (encoding is not null)
            headers.ContentEncoding = encoding;
        context.Response.ContentLength = payload.Length;

        if (HttpMethods.IsHead(context.Request.Method))
            return;

        await context.Response.Body.WriteAsync(payload, context.RequestAborted);
    }

    internal static bool MatchesETag(Microsoft.Extensions.Primitives.StringValues ifNoneMatch, string etag)
    {
        foreach (var raw in ifNoneMatch)
        {
            if (string.IsNullOrEmpty(raw)) continue;
            foreach (var part in raw.Split(','))
            {
                var trimmed = part.Trim();
                if (trimmed == "*" || trimmed == etag || (trimmed.StartsWith("W/", StringComparison.Ordinal) && trimmed[2..] == etag))
                    return true;
            }
        }
        return false;
    }

    internal static void AppendVary(IHeaderDictionary headers, string token)
    {
        var existing = headers.Vary.ToString();
        if (existing.Contains(token, StringComparison.OrdinalIgnoreCase)) return;
        headers.Append("Vary", token);
    }

    private static bool Accepts(string accept, string encoding)
    {
        if (string.IsNullOrEmpty(accept)) return false;
        foreach (var part in accept.Split(','))
        {
            var item = part.Trim();
            var semi = item.IndexOf(';');
            var name = semi >= 0 ? item[..semi].Trim() : item;
            if (!name.Equals(encoding, StringComparison.OrdinalIgnoreCase)) continue;
            if (semi >= 0 && item[(semi + 1)..].Replace(" ", "").Contains("q=0", StringComparison.OrdinalIgnoreCase)
                && !item[(semi + 1)..].Replace(" ", "").Contains("q=0.", StringComparison.OrdinalIgnoreCase))
                return false;
            return true;
        }
        return false;
    }

    private static byte[] CompressGzip(byte[] raw, CompressionLevel level)
    {
        using var ms = new MemoryStream(raw.Length / 2 + 64);
        using (var gz = new GZipStream(ms, level, leaveOpen: true))
            gz.Write(raw, 0, raw.Length);
        return ms.ToArray();
    }

    private static byte[] CompressBrotli(byte[] raw, CompressionLevel level)
    {
        using var ms = new MemoryStream(raw.Length / 2 + 64);
        using (var br = new BrotliStream(ms, level, leaveOpen: true))
            br.Write(raw, 0, raw.Length);
        return ms.ToArray();
    }
}
