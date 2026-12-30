using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Suban;
using Xunit;

namespace Suban.Tests;

public sealed class AssetBundlerAndDemoHostTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task AssetBundler_BuildsReaderBundlesOpenStyleAndServesPreCompressedAssets()
    {
        var assets = factory.Services.GetRequiredService<AssetBundler>();
        Assert.StartsWith("/assets/reader.", assets.Css("reader"));
        Assert.StartsWith("/assets/reader.", assets.Js("reader"));
        Assert.StartsWith("/assets/wenkai.", assets.Css("wenkai"));
        Assert.Contains(".stanza", assets.OpenStyle.Css);
        Assert.Contains(".drama-cue", assets.OpenStyle.Css);

        using var client = factory.CreateClient();
        var cssRes = await client.GetAsync(assets.Css("reader"));
        Assert.Equal(HttpStatusCode.OK, cssRes.StatusCode);
        Assert.Equal("text/css", cssRes.Content.Headers.ContentType?.MediaType);
        Assert.Contains("immutable", cssRes.Headers.CacheControl?.ToString() ?? "");
        var cssBody = await cssRes.Content.ReadAsStringAsync();
        Assert.Contains("html[data-flow=\"page\"] .toc-dock", cssBody);
        Assert.Contains("html[data-flow=\"page\"]:has(.toc-dock) .open-toc { display: none; }", cssBody);

        var jsRes = await client.GetAsync(assets.Js("reader"));
        Assert.Equal(HttpStatusCode.OK, jsRes.StatusCode);
        var jsBody = await jsRes.Content.ReadAsStringAsync();
        Assert.Contains("__dengxiaPager", jsBody);
        Assert.Contains("__dengxiaMarks", jsBody);
        Assert.Contains("aria-keyshortcuts", jsBody);
        Assert.Contains("isPageTapGesture", jsBody);

        var katexRes = await client.GetAsync(assets.KatexCssUrl);
        Assert.Equal(HttpStatusCode.OK, katexRes.StatusCode);

        var katexJsRes = await client.GetAsync(assets.KatexJsUrl);
        Assert.Equal(HttpStatusCode.OK, katexJsRes.StatusCode);
        var katexJs = await katexJsRes.Content.ReadAsStringAsync();
        Assert.Contains("mhchem", katexJs);

        Assert.Contains("--ink-zhu:", assets.OpenStyle.Css);
        Assert.Contains("--accent-text:", assets.OpenStyle.Css);
    }

    [Fact]
    public async Task DemoHost_IconsIncludeDownArrowAndExtensionRendersFigure()
    {
        using var client = factory.CreateClient();
        var html = await client.GetStringAsync("/read/zhuangzi/02");
        Assert.Contains("id=\"i-down\"", html);
    }

    [Theory]
    [InlineData("/read/zhuangzi/02", "class=\"text\"", "demo-ext")]
    [InlineData("/read/hongloumeng/023", "class=\"text novel\"", "novel-head")]
    [InlineData("/read/modern-demo/01", "class=\"text modern\"", "tb-method")]
    [InlineData("/read/sushi-ci/dielianhua", "class=\"text poetry\"", "class=\"stanza\"")]
    [InlineData("/read/doueyuan/act-1", "class=\"text drama\"", "class=\"drama-aria\"")]
    [InlineData("/read/shakespeare/sonnet-18", "class=\"text multilingual\"", "data-has-parallel=\"1\"")]
    public async Task DemoHost_RendersAllSixReadingProfilesCleanly(string path, string expectedClass, string expectedMarker)
    {
        using var client = factory.CreateClient();
        var res = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var html = await res.Content.ReadAsStringAsync();

        Assert.Contains(expectedClass, html);
        Assert.Contains(expectedMarker, html);
        Assert.Contains("class=\"toc-dock\" popovertarget=\"toc\"", html);
        Assert.Contains("id=\"reader-meta\"", html);
        Assert.DoesNotContain("))</script>", html);
        Assert.Contains("data-reader-prefs", html.Replace("r.dataset.readerPrefs", "data-reader-prefs"));
    }

    [Fact]
    public async Task DemoHost_RendersTraditionalChineseWhenAcceptLanguageIsHant()
    {
        using var client = factory.CreateClient();
        using var req = new HttpRequestMessage(HttpMethod.Get, "/read/sushi-ci/dielianhua");
        req.Headers.Add("Accept-Language", "zh-Hant");
        var res = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var html = await res.Content.ReadAsStringAsync();

        Assert.Contains("lang=\"zh-Hant\"", html);
        Assert.Contains("殘紅", html);
    }

    [Fact]
    public void AssetBundler_ResolvesPublishedRclStaticFontsUnderPackageIdDirectory()
    {
        var temp = Path.Combine(Path.GetTempPath(), "suban-publish-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var webRoot = Path.Combine(temp, "wwwroot");
            var fontDir = Path.Combine(webRoot, "_content", "Xnoetic.Suban", "fonts", "wenkai");
            Directory.CreateDirectory(fontDir);
            var fakeFont = Path.Combine(fontDir, "common-0.woff2");
            File.WriteAllBytes(fakeFont, [0x77, 0x4F, 0x46, 0x32]);

            var env = new IsolatedWebHostEnvironment(temp, webRoot);
            var bundler = new AssetBundler(env);
            Assert.True(bundler.TryResolveStaticFile("fonts/wenkai/common-0.woff2", out var resolved, out var contentType));
            Assert.Equal(Path.GetFullPath(fakeFont), Path.GetFullPath(resolved));
            Assert.Equal("font/woff2", contentType);
        }
        finally
        {
            if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
        }
    }

    private sealed class IsolatedWebHostEnvironment(string contentRoot, string webRoot) : Microsoft.AspNetCore.Hosting.IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "IsolatedHost";
        public Microsoft.Extensions.FileProviders.IFileProvider WebRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
        public string WebRootPath { get; set; } = webRoot;
        public string EnvironmentName { get; set; } = "Production";
        public string ContentRootPath { get; set; } = contentRoot;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
}
