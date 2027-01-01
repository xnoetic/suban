using System.Net;
using System.Text.Encodings.Web;
using System.Text.Unicode;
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
    public async Task AnnotationCreditAndInlineNoteNameReachTheReaderMeta()
    {
        var html = await Page("/read/sushi-ci/dielianhua");
        Assert.Contains("\"annotationCredit\":\"注释由 示例模型 v1 生成\"", html);
        Assert.Contains("\"annotationModel\":\"示例模型\"", html);
        Assert.Contains("\"annotationVersion\":\"v1\"", html);
        Assert.Contains("\"inlineNoteName\":\"注释\"", html);
    }

    [Fact]
    public void AnnotationCreditFillsGenericPlaceholdersAndCanBeOverridden()
    {
        var meta = new ReaderMeta("b", "1", false, [], [], []);
        var authored = new ReaderHostOptions
        {
            AnnotationModel = "DeepSeek V4.1 Flash",
            AnnotationVersion = "1214",
            InlineNoteName = " 注释 ",
        }.Rename(meta);
        Assert.Equal("注释由 DeepSeek V4.1 Flash 1214 生成", authored.AnnotationCredit);
        Assert.Equal("DeepSeek V4.1 Flash", authored.AnnotationModel);
        Assert.Equal("1214", authored.AnnotationVersion);
        Assert.Equal("注释", authored.InlineNoteName);
        var authoredJson = authored.ToSafeJson();
        Assert.Contains("\"annotationCredit\":\"注释由 DeepSeek V4.1 Flash 1214 生成\"", authoredJson);
        Assert.Contains("\"annotationModel\":\"DeepSeek V4.1 Flash\"", authoredJson);
        Assert.Contains("\"annotationVersion\":\"1214\"", authoredJson);

        var modelOnly = new ReaderHostOptions { AnnotationModel = "DeepSeek V4.1 Flash" }.Rename(meta);
        Assert.Equal("注释由 DeepSeek V4.1 Flash 生成", modelOnly.AnnotationCredit);
        Assert.Equal("DeepSeek V4.1 Flash", modelOnly.AnnotationModel);
        Assert.Null(modelOnly.AnnotationVersion);

        var versionOnly = new ReaderHostOptions { AnnotationVersion = "1214" }.Rename(meta);
        Assert.Equal("注释由版本 1214 生成", versionOnly.AnnotationCredit);
        Assert.Null(versionOnly.AnnotationModel);
        Assert.Equal("1214", versionOnly.AnnotationVersion);

        var custom = new ReaderHostOptions
        {
            AnnotationCredit = "校注 · {model}（{version}）",
            AnnotationModel = "某模型",
            AnnotationVersion = "v2",
        }.Rename(meta);
        Assert.Equal("校注 · 某模型（v2）", custom.AnnotationCredit);
        Assert.Null(custom.AnnotationModel);
        Assert.Null(custom.AnnotationVersion);

        var fixedText = new ReaderHostOptions { AnnotationCredit = "本站自注" }.Rename(meta);
        Assert.Equal("本站自注", fixedText.AnnotationCredit);
        Assert.Null(fixedText.AnnotationModel);
        Assert.Null(fixedText.AnnotationVersion);

        var blank = new ReaderHostOptions { AnnotationCredit = "由 {model} 生成" }.Rename(meta);
        Assert.Null(blank.AnnotationCredit);
        Assert.Null(blank.AnnotationModel);
        Assert.Null(blank.AnnotationVersion);
        Assert.Same(meta, ReaderHostOptions.Default.Rename(meta));
    }

    [Fact]
    public void InlineNoteScreenReaderLabelUsesTheHostName()
    {
        var encoder = HtmlEncoder.Create(UnicodeRanges.All);
        var seq = 0;
        var html = InlineHtmlRenderer.Render("昔者庄周梦为胡蝶（自喻适志与）。", [], encoder, ref seq, inlineNoteLabel: "注释");
        Assert.Contains("aria-label=\"展开注释\"", html);
        Assert.DoesNotContain("原书夹注", html);
        seq = 0;
        Assert.Contains("aria-label=\"展开原书夹注\"", InlineHtmlRenderer.Render("庄周（注）", [], encoder, ref seq));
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
