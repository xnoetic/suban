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

        var jsRes = await client.GetAsync(assets.Js("reader"));
        Assert.Equal(HttpStatusCode.OK, jsRes.StatusCode);
        var jsBody = await jsRes.Content.ReadAsStringAsync();
        Assert.Contains("__dengxiaPager", jsBody);
        Assert.Contains("__dengxiaMarks", jsBody);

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
}
