using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Suban;
using Xunit;

namespace Suban.Tests;

/// <summary>宿主给两层改名、在页头放自己的东西；都不设时页面和原来一样。</summary>
public sealed class ReaderHostOptionsTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private async Task<string> Page(string path)
    {
        using var client = factory.CreateClient();
        return WebUtility.HtmlDecode(await client.GetStringAsync(path));
    }

    [Fact]
    public async Task LayersKeepTheirUsualNamesWhenTheHostSaysNothing()
    {
        var html = await Page("/read/zhuangzi/02");
        Assert.Contains("<span class=\"fold-label\">白话释义</span>", html);
        Assert.Contains("<span class=\"fold-label\">历代古注</span>", html);
        Assert.Contains("aria-label=\"古注版本\"", html);
        Assert.Contains("</svg>收起白话</button>", html);
        Assert.Contains(">展开古注</button>", html);
        Assert.Contains("\"key\":\"gloss\",\"label\":\"白话\"", html);
        Assert.Contains("\"key\":\"commentary\",\"label\":\"历代古注\"", html);
    }

    [Fact]
    public async Task HostNamesReachLabelsButtonsAndScreenReaderText()
    {
        var html = await Page("/read/sushi-ci/dielianhua");
        Assert.Contains("<span class=\"fold-label\">导读</span>", html);
        Assert.Contains("<span class=\"fold-label\">注释</span>", html);
        Assert.Contains("aria-label=\"注释版本\"", html);
        Assert.Matches("class=\"gloss-toggle\"[^>]*data-name=\"导读\"[^>]*><svg.*</svg>收起导读</button>", html);
        Assert.Matches("class=\"commentary-toggle\"[^>]*data-name=\"注释\"[^>]*>展开注释</button>", html);
        Assert.Contains("\"key\":\"gloss\",\"label\":\"导读\"", html);
        Assert.Contains("\"key\":\"commentary\",\"label\":\"注释\"", html);
        Assert.DoesNotContain("白话", html);
        Assert.DoesNotContain("古注", html);
    }

    [Fact]
    public async Task HeadSlotsSitBeforeTheTitleAndAtTheEndOfTheHeadLine()
    {
        var html = await Page("/read/sushi-ci/dielianhua");
        Assert.Matches("<header class=\"page-head\">\\s*<a class=\"demo-mark\"[^>]*>素版</a>\\s*<h1", html);
        Assert.Matches("展开注释</button>\\s*<button class=\"demo-ask\"[^>]*>问一问</button>\\s*</p>\\s*</header>", html);
    }

    [Fact]
    public async Task UnsetHeadSlotsLeaveNothingBehind()
    {
        var html = await Page("/read/zhuangzi/02");
        Assert.Matches("<header class=\"page-head\">\\s*<h1", html);
        Assert.Matches("展开古注</button>\\s*</p>\\s*</header>", html);
    }

    [Fact]
    public void RenamingAlsoCoversTheParallelTrackMadeFromTheGloss()
    {
        ParallelTrackDto Track(string slug, string source, bool fromGloss) =>
            new(slug, "白话释义", "随章对读", "classical-modern", "zh-Hans", source, null, "section", fromGloss, []);
        var meta = new ReaderMeta("b", "1", false, [new LayerInfo("gloss", "白话", "zhu", 1, false), new LayerInfo("variant", "校记", "qing", 1, false)], [], [],
            Parallel: new ParallelMetaDto("原文", "", "zh-Hans", "classical",
                [Track("gloss", "灯下白话释义", true), Track("noted", "某书", true), Track("trans", "灯下白话释义", false)]));

        Assert.Same(meta, ReaderHostOptions.Default.Rename(meta));

        var named = new ReaderHostOptions { GlossName = "导读" }.Rename(meta);
        Assert.Equal(["导读", "校记"], named.Layers.Select(l => l.Label));
        Assert.Equal(["导读", "导读", "白话释义"], named.Parallel!.Tracks.Select(t => t.Label));
        Assert.Equal(["", "某书", "灯下白话释义"], named.Parallel.Tracks.Select(t => t.Source));
    }
}
