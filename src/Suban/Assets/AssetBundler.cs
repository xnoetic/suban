using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;

namespace Suban;

/// <summary>
/// 宿主可传入的资产打包配置，用于在素版默认阅读包之上追加站点自己的样式、脚本或覆盖变量表。
/// </summary>
public sealed class AssetBundlerOptions
{
    /// <summary>宿主站点壳子 CSS，插入在素版 tokens.css 之后、read.css 之前（如灯下的 site.css）。</summary>
    public List<string> ReaderShellCss { get; } = [];

    /// <summary>宿主正文扩展 CSS，插入在 parallel.css 之后、figures.css 与 pager.css 之前（如灯下的 artifacts.css）。</summary>
    public List<string> ReaderBeforeFiguresCss { get; } = [];

    /// <summary>宿主额外 CSS 文件，按顺序附在素版默认 reader CSS 之后。</summary>
    public List<string> ExtraReaderCss { get; } = [];

    /// <summary>宿主站点壳子 JS，插入在 script.js 之后、read.js 之前（如灯下的 account.js）。</summary>
    public List<string> ReaderShellJs { get; } = [];

    /// <summary>宿主正文扩展 JS，插入在 math-render.js 之后、marks.js 之前（如灯下的 artifacts.js）。</summary>
    public List<string> ReaderBeforeMarksJs { get; } = [];

    /// <summary>宿主额外阅读页 JS 入口模块，插入在 inserts.js 之后、pager.js 之前。</summary>
    public List<string> ExtraReaderJs { get; } = [];

    /// <summary>额外的动态 import 重写规则（例如将 import('./ask.js') 指向宿主自定义 ask 包）。</summary>
    public List<(string From, string To)> ExtraReaderDynamicRewrites { get; } = [];

    /// <summary>在素版构建默认 reader 包之前运行的回调（此时 wenkai 与 share-card 已就绪，可先注册 ask 等懒加载包并写入 ExtraReaderDynamicRewrites）。</summary>
    public Action<AssetBundler, AssetBundlerOptions>? PreConfigure { get; set; }

    /// <summary>自定义构建回调，供宿主注册额外页型（如 catalog/home/bench/admin）的 CSS/JS 包。</summary>
    public Action<AssetBundler>? Configure { get; set; }
}

/// <summary>
/// 启动时将素版内置及宿主叠加的 CSS 与零依赖 ES 模块按页型拓扑合并并做最优预压缩（Brotli + Gzip），
/// 消除多文件渲染阻塞与模块瀑布流，同时保持零外部构建器依赖与单目录发布镜像兼容。
/// </summary>
public sealed partial class AssetBundler
{
    public sealed record Bundle(string Url, string ContentType, PreCompressed Data);
    public sealed record ReaderStyle(string Version, string Css);

    private static readonly Assembly SubanAssembly = typeof(AssetBundler).Assembly;
    private static readonly FileExtensionContentTypeProvider MimeTypes = new();

    private readonly string? _hostRoot;
    private readonly string? _subanDevRoot;
    private readonly Dictionary<string, Bundle> _byFile = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _cssFiles = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _cssUrls = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _inlineCss = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _jsFiles = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _jsUrls = new(StringComparer.Ordinal);

    /// <summary>开放接口正文层样式：按显式规则清单从 tokens/read/annotations/figures/poetry/drama 抽取，单一真相源。</summary>
    public ReaderStyle OpenStyle { get; }

    /// <summary>内联到 &lt;head&gt; 的首屏明暗主题脚本。</summary>
    public string ThemeScript { get; }

    /// <summary>自托管 KaTeX 样式与（含 mhchem 化学扩展合并后的）脚本带哈希地址。</summary>
    public string KatexCssUrl { get; }
    public string KatexJsUrl { get; }
    public string MhchemJsUrl { get; }

    /// <summary>全站资源包总指纹，供页面缓存版本联动。</summary>
    public string Version { get; private set; } = "";

    public AssetBundler(IWebHostEnvironment env, AssetBundlerOptions? options = null)
    {
        options ??= new AssetBundlerOptions();

        var hostRoot = env.WebRootPath;
        if (string.IsNullOrEmpty(hostRoot) || !Directory.Exists(hostRoot))
            hostRoot = Path.Combine(env.ContentRootPath, "wwwroot");
        _hostRoot = Directory.Exists(hostRoot) ? hostRoot : null;

        // 本地源码直连时自动探测素版 wwwroot 物理路径（优先宿主覆盖，其次素版物理目录，最终兜底 RCL 嵌入资源）。
        _subanDevRoot = LocateSubanWwwRoot(env.ContentRootPath);

        var theme = ReadText("theme.js");
        if (theme.Contains("</script", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("theme.js 不能包含 </script。");
        ThemeScript = theme;

        KatexCssUrl = RegisterRawText("katex/katex-woff2.css", "katex", "css", "text/css; charset=utf-8", "/katex/katex-woff2.css");
        KatexJsUrl = RegisterCombinedRawAsset(["katex/katex.min.js", "katex/mhchem.min.js"], "katex", "js", "application/javascript; charset=utf-8", "/katex/katex.min.js");
        MhchemJsUrl = RegisterRawText("katex/mhchem.min.js", "mhchem", "js", "application/javascript; charset=utf-8", "/katex/mhchem.min.js");

        // 字形分片索引单独缓存。阅读页用于注体，其余页面到分享时选楷体才载入。
        RegisterCss("wenkai", "fonts/wenkai.css");

        // 默认按需懒加载 share-card
        var shareCardUrl = RegisterJs("share-card", ["share-card.js"],
            dynamicRewrites: [("'/fonts/wenkai.css'", $"'{Css("wenkai")}'")],
            reExportFrom: "share-card.js");

        // 允许宿主先注册 ask / core.wasm 等辅助包，并将动态重写规则加入 options 再统一构建 reader 包
        options.PreConfigure?.Invoke(this, options);

        // 默认 reader CSS 包（保持严格级联次序：令牌 → 宿主壳子 → 阅读正文/批校 → 宿主扩展 → 图解/诗词/戏曲/划线/分享 → 翻页）
        string[] readerCss =
        [
            "tokens.css",
            .. options.ReaderShellCss,
            "read.css", "annotations.css", "gloss.css", "enrichment.css", "parallel.css",
            .. options.ReaderBeforeFiguresCss,
            "figures.css", "poetry.css", "drama.css",
            "marks.css", "share.css", "share-card.css", "pager.css",
            .. options.ExtraReaderCss,
        ];
        RegisterCss("reader", readerCss);

        // 默认 reader JS 包（零业务耦合：纯素版阅读器 + 宿主按顺序嵌入模块，pager.js 始终殿后）
        string[] readerJs =
        [
            "script.js",
            .. options.ReaderShellJs,
            "punct.js", "read.js", "reader-chrome.js", "reader-prefs.js",
            "annotations.js", "enrichment.js", "math-render.js",
            .. options.ReaderBeforeMarksJs,
            "marks.js", "sidenotes.js", "parallel.js", "inserts.js", "case.js",
            .. options.ExtraReaderJs,
            "pager.js",
        ];
        var rewrites = new List<(string From, string To)>
        {
            ("import('./share-card.js')", $"import('{shareCardUrl}')"),
        };
        rewrites.AddRange(options.ExtraReaderDynamicRewrites);
        RegisterJs("reader", readerJs, dynamicRewrites: [.. rewrites]);

        // 基础壳子包
        RegisterCss("base", ["tokens.css", .. options.ReaderShellCss]);
        RegisterJs("base", ["script.js", .. options.ReaderShellJs]);

        // 允许宿主继续注册站点自己的业务包（如 catalog/home/bench/admin 等）
        options.Configure?.Invoke(this);

        RefreshVersion();
        OpenStyle = BuildOpenStyle();
    }

    public string Css(string name) => _cssUrls[name];
    public string? InlineCss(string name) => _inlineCss.GetValueOrDefault(name);
    public string Js(string name) => _jsUrls[name];
    public bool TryGet(string file, out Bundle? bundle) => _byFile.TryGetValue(file, out bundle);

    public string RegisterCss(string name, params string[] files)
    {
        var sb = new StringBuilder();
        foreach (var file in files)
        {
            if (sb.Length > 0) sb.Append('\n');
            sb.Append(ReadText(file));
        }
        var data = PreCompressed.From(sb.ToString(), CompressionLevel.Optimal);
        var fileName = $"{name}.{data.Hash[..12]}.css";
        var url = $"/assets/{fileName}";
        if (_cssFiles.TryGetValue(name, out var prevFile) && prevFile != fileName)
            _byFile.Remove(prevFile);
        _cssFiles[name] = fileName;
        _byFile[fileName] = new(url, "text/css; charset=utf-8", data);
        _cssUrls[name] = url;
        RefreshVersion();
        return url;
    }

    public void RegisterInlineCss(string name, params string[] files)
    {
        var sb = new StringBuilder();
        foreach (var file in files)
        {
            if (sb.Length > 0) sb.Append('\n');
            sb.Append(ReadText(file));
        }
        var css = sb.ToString();
        if (css.Contains("</style", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"内联样式包 {name} 不能包含 </style。");
        _inlineCss[name] = css;
    }

    public string RegisterJs(
        string name,
        IReadOnlyList<string> entries,
        (string From, string To)[]? dynamicRewrites = null,
        string? reExportFrom = null)
    {
        var sb = new StringBuilder();
        var reExports = AppendModules(sb, name, entries, dynamicRewrites ?? [], reExportFrom);
        if (reExports is { Count: > 0 })
            sb.Append("export const { ").Append(string.Join(", ", reExports)).Append(" } = __m[\"./").Append(reExportFrom).AppendLine("\"];");
        var url = AddJs(name, sb);
        RefreshVersion();
        return url;
    }

    public string RegisterRawAsset(string relativePath, string stem, string ext, string contentType, string fallbackUrl, CompressionLevel level = CompressionLevel.Fastest)
    {
        if (!TryReadBytes(relativePath, out var raw))
            return fallbackUrl;
        return RegisterBytes(raw, stem, ext, contentType, level);
    }

    public string RegisterBytes(byte[] raw, string stem, string ext, string contentType, CompressionLevel level = CompressionLevel.Fastest)
    {
        var data = PreCompressed.From(raw, level);
        var fileName = $"{stem}.{data.Hash[..12]}.{ext}";
        var url = $"/assets/{fileName}";
        _byFile[fileName] = new(url, contentType, data);
        RefreshVersion();
        return url;
    }

    public string RegisterCombinedRawAsset(string[] relativePaths, string stem, string ext, string contentType, string fallbackUrl, CompressionLevel level = CompressionLevel.Optimal)
    {
        var sb = new StringBuilder();
        foreach (var rel in relativePaths)
        {
            if (!TryReadText(rel, out var text))
                return fallbackUrl;
            if (sb.Length > 0) sb.Append(";\n");
            sb.Append(text);
        }
        var data = PreCompressed.From(sb.ToString(), level);
        var fileName = $"{stem}.{data.Hash[..12]}.{ext}";
        var url = $"/assets/{fileName}";
        _byFile[fileName] = new(url, contentType, data);
        RefreshVersion();
        return url;
    }

    private string RegisterRawText(string relativePath, string stem, string ext, string contentType, string fallbackUrl)
    {
        if (!TryReadText(relativePath, out var text))
            return fallbackUrl;
        var data = PreCompressed.From(text, CompressionLevel.Optimal);
        var fileName = $"{stem}.{data.Hash[..12]}.{ext}";
        var url = $"/assets/{fileName}";
        _byFile[fileName] = new(url, contentType, data);
        return url;
    }

    private void RefreshVersion()
    {
        var fp = string.Join('\n', _byFile.Keys.Order(StringComparer.Ordinal));
        Version = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(fp)))[..12];
    }

    public const string ModuleRegistryHeader = "const __m = (window.__dengxiaModules ||= Object.create(null));\n";

    public string AddJsBundle(string name, string content)
    {
        var data = PreCompressed.From(content, CompressionLevel.Optimal);
        var fileName = $"{name}.{data.Hash[..12]}.js";
        var url = $"/assets/{fileName}";
        if (_jsFiles.TryGetValue(name, out var prevFile) && prevFile != fileName)
            _byFile.Remove(prevFile);
        _jsFiles[name] = fileName;
        _byFile[fileName] = new(url, "application/javascript; charset=utf-8", data);
        _jsUrls[name] = url;
        RefreshVersion();
        return url;
    }

    private string AddJs(string name, StringBuilder body) => AddJsBundle(name, body.ToString());

    public IReadOnlyList<string>? AppendModules(
        StringBuilder sb,
        string name,
        IReadOnlyList<string> entries,
        (string From, string To)[] dynamicRewrites,
        string? exportsOf)
    {
        var ordered = new List<string>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        var sources = new Dictionary<string, string>(StringComparer.Ordinal);

        void Visit(string file)
        {
            if (visited.Contains(file)) return;
            if (!visiting.Add(file))
                throw new InvalidDataException($"JS 模块存在循环依赖：{file}");
            var src = ReadText(file);
            sources[file] = src;
            foreach (Match m in StaticImport().Matches(src))
            {
                var dep = m.Groups["dep"].Value;
                if (dep.StartsWith("./", StringComparison.Ordinal))
                    Visit(dep[2..]);
            }
            visiting.Remove(file);
            visited.Add(file);
            ordered.Add(file);
        }

        foreach (var entry in entries) Visit(entry);

        sb.Append(ModuleRegistryHeader);
        IReadOnlyList<string>? found = null;
        var matched = new bool[dynamicRewrites.Length];
        foreach (var file in ordered)
        {
            var src = sources[file];
            for (var i = 0; i < dynamicRewrites.Length; i++)
            {
                var (from, to) = dynamicRewrites[i];
                if (!src.Contains(from, StringComparison.Ordinal)) continue;
                src = src.Replace(from, to, StringComparison.Ordinal);
                matched[i] = true;
            }

            var (body, exports) = TransformModule(file, src);
            var key = $"./{file}";
            if (exports.Count > 0)
            {
                sb.Append("if (!__m[\"").Append(key).AppendLine("\"]) {");
                sb.Append("  __m[\"").Append(key).AppendLine("\"] = (() => {");
                sb.AppendLine("    \"use strict\";");
                sb.AppendLine(body);
                sb.Append("    return { ").Append(string.Join(", ", exports)).AppendLine(" };");
                sb.AppendLine("  })();");
                sb.AppendLine("}");
                if (file == exportsOf) found = exports;
            }
            else
            {
                sb.AppendLine("(() => {");
                sb.AppendLine("  \"use strict\";");
                sb.AppendLine(body);
                sb.AppendLine("})();");
            }
        }
        for (var i = 0; i < dynamicRewrites.Length; i++)
            if (!matched[i])
                throw new InvalidDataException($"JS 包 {name} 里没有 {dynamicRewrites[i].From}，打包时换不了地址。");
        return found;
    }

    public static (string Body, List<string> Exports) TransformModule(string file, string src)
    {
        var exports = new List<string>();
        var body = StaticImport().Replace(src, m =>
        {
            var dep = m.Groups["dep"].Value;
            var spec = m.Groups["spec"].Value;
            var bindings = spec.Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(p =>
                {
                    var trimmed = p.Trim();
                    var parts = AliasSplit().Split(trimmed);
                    return parts.Length == 2 ? $"{parts[0].Trim()}: {parts[1].Trim()}" : trimmed;
                });
            return $"const {{ {string.Join(", ", bindings)} }} = __m[\"{dep}\"];";
        });

        body = ExportDecl().Replace(body, m =>
        {
            var name = m.Groups["name"].Value;
            exports.Add(name);
            return m.Groups["decl"].Value;
        });

        if (LeftoverEsm().IsMatch(body))
            throw new InvalidDataException($"JS 模块 {file} 包含打包器未支持的 import/export 语法。");

        return (body, exports);
    }

    private ReaderStyle BuildOpenStyle()
    {
        var sb = new StringBuilder(16 * 1024);

        void AppendBlocks(string file, Func<string, bool> keep)
        {
            if (!TryReadText(file, out var css)) return;
            foreach (var block in SplitTopLevelCss(css))
            {
                var header = block.Header.Trim();
                if (header.Length == 0 || !keep(header)) continue;
                if (block.Full.Contains("url(", StringComparison.OrdinalIgnoreCase)) continue;
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(block.Full.Trim());
            }
        }

        AppendBlocks("tokens.css", h =>
            h == ":root"
            || h.StartsWith("@media (prefers-color-scheme: dark)", StringComparison.Ordinal)
            || h == ":root[data-theme=\"light\"]"
            || h == ":root[data-theme=\"dark\"]"
            || h == ":root, [lang=\"zh-Hans\"]"
            || h == "[lang=\"zh-Hant\"]");

        AppendBlocks("read.css", h =>
            h == ".reading"
            || h == ".reading ::selection"
            || h.StartsWith(".text", StringComparison.Ordinal)
            || h.StartsWith(".verse", StringComparison.Ordinal)
            || h.StartsWith(":is(.text", StringComparison.Ordinal));

        AppendBlocks("annotations.css", h =>
            h.StartsWith("html[data-size=", StringComparison.Ordinal)
            || h.StartsWith("html[data-leading=", StringComparison.Ordinal)
            || h.StartsWith("html[data-measure=", StringComparison.Ordinal)
            || h.StartsWith("html[data-indent=", StringComparison.Ordinal)
            || h.StartsWith("html[data-note-font=", StringComparison.Ordinal)
            || h == ".text .inote-raw");

        AppendBlocks("figures.css", h =>
            h.StartsWith(".wx-", StringComparison.Ordinal)
            || h == ".case"
            || h.StartsWith(".case ", StringComparison.Ordinal)
            || h.StartsWith(".case.", StringComparison.Ordinal)
            || h.StartsWith(".case-", StringComparison.Ordinal)
            || h == ".pillars"
            || h.StartsWith(".pillar", StringComparison.Ordinal)
            || h == ".when"
            || h.StartsWith(".canggan", StringComparison.Ordinal)
            || h.StartsWith(".nayin", StringComparison.Ordinal)
            || h.StartsWith(".tie-", StringComparison.Ordinal)
            || h == ".luck"
            || h.StartsWith(".luck ", StringComparison.Ordinal)
            || h.StartsWith(".luck-", StringComparison.Ordinal)
            || h == ".annual"
            || h.StartsWith(".annual ", StringComparison.Ordinal)
            || h.StartsWith(".annual-", StringComparison.Ordinal)
            || h.StartsWith("@container (max-width: 34rem)", StringComparison.Ordinal)
            || h.StartsWith("@container (max-width: 30rem)", StringComparison.Ordinal)
            || h.StartsWith("@media (max-width: 480px)", StringComparison.Ordinal));

        AppendBlocks("poetry.css", _ => true);
        AppendBlocks("drama.css", _ => true);

        var result = sb.ToString();
        var ver = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(result)))[..12];
        return new(ver, result);
    }

    private static IEnumerable<(string Header, string Full)> SplitTopLevelCss(string css)
    {
        var i = 0;
        var n = css.Length;
        while (i < n)
        {
            while (i < n)
            {
                if (char.IsWhiteSpace(css[i])) { i++; continue; }
                if (i + 1 < n && css[i] == '/' && css[i + 1] == '*')
                {
                    var end = css.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    i = end < 0 ? n : end + 2;
                    continue;
                }
                break;
            }
            if (i >= n) break;
            var start = i;
            var brace = -1;
            var depth = 0;
            while (i < n)
            {
                if (i + 1 < n && css[i] == '/' && css[i + 1] == '*')
                {
                    var end = css.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    i = end < 0 ? n : end + 2;
                    continue;
                }
                if (css[i] is '"' or '\'')
                {
                    var q = css[i++];
                    while (i < n && css[i] != q) { if (css[i] == '\\') i++; i++; }
                    if (i < n) i++;
                    continue;
                }
                if (css[i] == '{')
                {
                    if (depth == 0) brace = i;
                    depth++;
                }
                else if (css[i] == '}')
                {
                    depth--;
                    if (depth == 0) { i++; break; }
                }
                else if (css[i] == ';' && depth == 0)
                {
                    i++;
                    break;
                }
                i++;
            }
            if (brace > start)
            {
                var header = CssComment().Replace(css[start..brace], "").Trim();
                yield return (header, css[start..i]);
            }
        }
    }

    public string ReadText(string relative) =>
        TryReadText(relative, out var text)
            ? text
            : throw new FileNotFoundException($"找不到素版或宿主静态资源：{relative}");

    private bool TryReadText(string relative, out string text)
    {
        var norm = relative.Replace('\\', '/').TrimStart('/');
        if (_hostRoot is not null)
        {
            var hostPath = Path.Combine(_hostRoot, norm);
            if (File.Exists(hostPath))
            {
                text = File.ReadAllText(hostPath).ReplaceLineEndings("\n");
                return true;
            }
        }
        if (_subanDevRoot is not null)
        {
            var devPath = Path.Combine(_subanDevRoot, norm);
            if (File.Exists(devPath))
            {
                text = File.ReadAllText(devPath).ReplaceLineEndings("\n");
                return true;
            }
        }
        var resName = $"Suban.Assets.{norm}";
        using var stream = SubanAssembly.GetManifestResourceStream(resName);
        if (stream is not null)
        {
            using var reader = new StreamReader(stream, Encoding.UTF8);
            text = reader.ReadToEnd().ReplaceLineEndings("\n");
            return true;
        }
        text = "";
        return false;
    }

    private bool TryReadBytes(string relative, out byte[] bytes)
    {
        var norm = relative.Replace('\\', '/').TrimStart('/');
        if (_hostRoot is not null)
        {
            var hostPath = Path.Combine(_hostRoot, norm);
            if (File.Exists(hostPath))
            {
                bytes = File.ReadAllBytes(hostPath);
                return true;
            }
        }
        if (_subanDevRoot is not null)
        {
            var devPath = Path.Combine(_subanDevRoot, norm);
            if (File.Exists(devPath))
            {
                bytes = File.ReadAllBytes(devPath);
                return true;
            }
        }
        var resName = $"Suban.Assets.{norm}";
        using var stream = SubanAssembly.GetManifestResourceStream(resName);
        if (stream is not null)
        {
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            bytes = ms.ToArray();
            return true;
        }
        bytes = [];
        return false;
    }

    internal bool TryResolveStaticFile(string relative, out string fullPath, out string contentType)
    {
        fullPath = "";
        contentType = "application/octet-stream";
        var norm = relative.Replace('\\', '/').TrimStart('/');
        if (norm.Contains("..", StringComparison.Ordinal)) return false;

        foreach (var root in StaticRoots())
        {
            var candidate = Path.GetFullPath(Path.Combine(root, norm));
            var fullRoot = Path.GetFullPath(root);
            var rootPrefix = fullRoot.EndsWith(Path.DirectorySeparatorChar) ? fullRoot : fullRoot + Path.DirectorySeparatorChar;
            if (!candidate.StartsWith(rootPrefix, StringComparison.Ordinal)) continue;
            if (!File.Exists(candidate)) continue;
            fullPath = candidate;
            if (candidate.EndsWith(".woff2", StringComparison.OrdinalIgnoreCase))
                contentType = "font/woff2";
            else if (MimeTypes.TryGetContentType(candidate, out var ct))
                contentType = ct;
            return true;
        }
        return false;
    }

    private IEnumerable<string> StaticRoots()
    {
        if (!string.IsNullOrEmpty(_hostRoot)) yield return _hostRoot;
        if (!string.IsNullOrEmpty(_subanDevRoot)) yield return _subanDevRoot;
        // RCL 发布产物按 PackageId（Xnoetic.Suban）或程序集名（Suban）落于 wwwroot/_content/<id>/。
        foreach (var baseDir in new[] { _hostRoot, Path.Combine(AppContext.BaseDirectory, "wwwroot") })
        {
            if (string.IsNullOrEmpty(baseDir)) continue;
            foreach (var sub in new[] { "Xnoetic.Suban", "Suban" })
            {
                var published = Path.Combine(baseDir, "_content", sub);
                if (Directory.Exists(published)) yield return published;
            }
        }
    }

    private static string? LocateSubanWwwRoot(string contentRoot)
    {
        var dir = new DirectoryInfo(contentRoot);
        for (var i = 0; i < 6 && dir is not null; i++, dir = dir.Parent)
        {
            var direct = Path.Combine(dir.FullName, "src", "Suban", "wwwroot");
            if (Directory.Exists(direct)) return direct;
            var vendor = Path.Combine(dir.FullName, "vendor", "suban", "src", "Suban", "wwwroot");
            if (Directory.Exists(vendor)) return vendor;
            var srcSubmodule = Path.Combine(dir.FullName, "src", "suban", "src", "Suban", "wwwroot");
            if (Directory.Exists(srcSubmodule)) return srcSubmodule;
            var sibling = Path.Combine(dir.FullName, "suban", "src", "Suban", "wwwroot");
            if (Directory.Exists(sibling)) return sibling;
        }
        return null;
    }

    [GeneratedRegex(@"/\*[\s\S]*?\*/")]
    private static partial Regex CssComment();

    [GeneratedRegex(@"(?m)^import\s*\{\s*(?<spec>[^}]+)\s*\}\s*from\s*'(?<dep>\./[^']+)';?\s*$")]
    private static partial Regex StaticImport();

    [GeneratedRegex(@"\s+as\s+")]
    private static partial Regex AliasSplit();

    [GeneratedRegex(@"(?m)^export\s+(?<decl>(?:async\s+function|function|const)\s+(?<name>[A-Za-z_$][A-Za-z0-9_$]*))")]
    private static partial Regex ExportDecl();

    [GeneratedRegex(@"(?m)^\s*(?:import\s+|export\s+)")]
    private static partial Regex LeftoverEsm();
}

public static class AssetBundleEndpoints
{
    public static void MapAssets(this WebApplication app)
    {
        app.MapMethods("/assets/{file}", ["GET", "HEAD"], async (HttpContext context, string file, AssetBundler assets) =>
        {
            if (!assets.TryGet(file, out var bundle) || bundle is null)
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }
            await bundle.Data.WriteTo(context, bundle.ContentType, CacheRules.Forever);
        });

        // 霞鹜文楷分片字体与 KaTeX 字体统一直接由 /fonts/* 与 /katex/* 提供强缓存直出
        app.MapMethods("/fonts/{**path}", ["GET", "HEAD"], async (HttpContext context, string path, AssetBundler assets) =>
        {
            if (!assets.TryResolveStaticFile($"fonts/{path}", out var fullPath, out var contentType))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }
            context.Response.Headers.CacheControl = CacheRules.Forever;
            context.Response.ContentType = contentType;
            await context.Response.SendFileAsync(fullPath, context.RequestAborted);
        });

        app.MapMethods("/katex/{**path}", ["GET", "HEAD"], async (HttpContext context, string path, AssetBundler assets) =>
        {
            if (!assets.TryResolveStaticFile($"katex/{path}", out var fullPath, out var contentType))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }
            context.Response.Headers.CacheControl = CacheRules.Forever;
            context.Response.ContentType = contentType;
            await context.Response.SendFileAsync(fullPath, context.RequestAborted);
        });
    }
}
