using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Suban.Tests;

public sealed class SubanFragmentRendererTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public void ModernProse_RendersBandsNumberedHeadingsRubyPoetryAndCite()
    {
        var md = """
            ## 2·1·1 守恒关系

            在封闭系统中，总能量保持不变，满足 $E = mc^2$。

            ### 资料卡片

            史料所载制度变迁，皆有其社会经济根源。

            ——《示例史料选编》

            ### 思考与讨论

            （1）说明上述公式中各物理量的单位。

            ::: 诗
            白日依山尽，
            黄河入海流。
            :::

            「鹳（guàn）雀楼」在今山西永济，踌躇（chóuchú）良久。
            """;

        var rendered = SubanFragmentRenderer.RenderMarkdown("能量与变化", md, ReadingProfile.ModernProse);

        Assert.Equal(ReadingProfile.ModernProse, rendered.Profile);
        Assert.Equal("text modern", rendered.BodyClass);
        Assert.True(rendered.HasMath);
        Assert.Contains("class=\"sec-num\"", rendered.Html);
        Assert.Contains("class=\"tb-band tb-card\"", rendered.Html);
        Assert.Contains("class=\"tb-band tb-think\"", rendered.Html);
        Assert.Contains("class=\"quote-cite\"", rendered.Html);
        Assert.Contains("class=\"stanza\"", rendered.Html);
        Assert.Contains("<ruby>", rendered.Html);
        Assert.True(rendered.PlainChars > 50);
    }

    [Fact]
    public void Classical_RendersVerseInlineNotesCommentaryAndHantConversion()
    {
        var md = """
            > 昔者庄周梦为胡蝶。

            昔者庄周梦为胡蝶，栩栩然胡蝶也（自喻适志与！不知周也）。俄然觉，则蘧蘧（qú qú）然周也。

            原注：此明物化之理。
            """;

        var hans = SubanFragmentRenderer.RenderMarkdown("齐物论", md, ReadingProfile.Classical, Script.Hans);
        var hant = SubanFragmentRenderer.RenderMarkdown("齐物论", md, ReadingProfile.Classical, Script.Hant);

        Assert.Equal("text classical", hans.BodyClass);
        Assert.Contains("class=\"verse\"", hans.Html);
        Assert.Contains("class=\"inote\"", hans.Html);
        Assert.Contains("<ruby>", hans.Html);
        Assert.Contains("class=\"note\"", hans.Html);
        Assert.Equal(hans.PlainChars, hant.PlainChars);
        Assert.Contains("莊周", hant.Html);
        Assert.Contains("齊物論", hant.Title);
    }

    [Fact]
    public void DramaAndPoetry_AreInferredWhenProfileIsAuto()
    {
        var dramaMd = """
            ::: 剧本
            〔秋郊，长亭外。〕

            【正宫·端正好】碧云天，黄花地。

            莺莺　今日送君远行。
            :::
            """;
        var drama = SubanFragmentRenderer.RenderMarkdown("长亭送别", dramaMd, ReadingProfile.Auto);
        Assert.Equal(ReadingProfile.Drama, drama.Profile);
        Assert.Equal("text drama", drama.BodyClass);
        Assert.Contains("class=\"drama-cue\"", drama.Html);
        Assert.Contains("class=\"drama-line", drama.Html);

        var poetryMd = """
            ::: 诗
            一曲新词酒一杯，
            去年天气旧亭台。
            :::
            """;
        var poetry = SubanFragmentRenderer.RenderMarkdown("浣溪沙", poetryMd, ReadingProfile.Auto);
        Assert.Equal(ReadingProfile.Poetry, poetry.Profile);
        Assert.Equal("text poetry", poetry.BodyClass);
        Assert.Contains("class=\"stanza\"", poetry.Html);
    }

    [Fact]
    public void HtmlEncoding_PreventsScriptInjectionAndPreservesPlainTextLength()
    {
        var md = "测试 <script>alert(1)</script> 与正常正文。";
        var rendered = SubanFragmentRenderer.RenderMarkdown("安全检查", md, ReadingProfile.ModernProse);

        Assert.DoesNotContain("<script>", rendered.Html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", rendered.Html);

        var stripped = Regex.Replace(rendered.Html, "<[^>]+>", "");
        var decoded = System.Net.WebUtility.HtmlDecode(stripped);
        Assert.Equal(md, decoded);
        Assert.Equal(md.EnumerateRunes().Count(), rendered.PlainChars);
    }

    [Theory]
    [InlineData("## 第二节\n\n正文。", "第二节正文。")]
    [InlineData("# 另一个标题\n\n正文。", "另一个标题正文。")]
    [InlineData("# 另一个标题\n正文。", "另一个标题正文。")]
    [InlineData("# 篇名\n\n正文。", "正文。")]
    [InlineData("# 篇名\n正文。", "正文。")]
    [InlineData("", "")]
    public void LeadingHeading_IsDroppedOnlyWhenItRepeatsTheTitle(string markdown, string expected)
    {
        var rendered = SubanFragmentRenderer.RenderMarkdown("篇名", markdown, ReadingProfile.ModernProse);
        Assert.Equal(expected, PlainOf(rendered.Html));
        Assert.Equal(expected.EnumerateRunes().Count(), rendered.PlainChars);
    }

    [Fact]
    public void GlossSourceAndIllustrationAreKept()
    {
        var html = RenderBlocks(
            new Gloss(["释义"], "示例出处", "示例模型"),
            new Illustration("/a.webp", "图", "图题", 320, 200, "图源"));

        Assert.Contains("由 示例模型 撰写 · 示例出处", html);
        Assert.Contains("class=\"suban-figure\"", html);
        Assert.Contains("图题", html);
        Assert.Contains("图源", html);
    }

    [Fact]
    public void BlocksThatNeedTheReaderPageAreRejectedInsteadOfDropped()
    {
        Assert.Throws<NotSupportedException>(() => RenderBlocks(new Figure("toc")));
        Assert.Throws<NotSupportedException>(() => RenderBlocks(new DemoNoteBlock("扩展", "内容")));
        Assert.Throws<NotSupportedException>(() => RenderBlocks(new CommentaryGroup("g1", [])));
    }

    public static TheoryData<ReadingProfile, string> ParitySamples()
    {
        const string modern = """
            ## 2·1·1 守恒关系

            能量守恒 $E = mc^2$ 与脚注[1]，「鹳（guàn）雀楼」。

            $$a^2 + b^2 = c^2$$

            ### 资料卡片

            史料所载制度变迁，皆有其根源。

            ——《示例史料选编》

            ### 思考与讨论

            （1）说明各物理量的单位。

            A. 第一项

            ### 读读写写

            踌躇　徘徊　斟酌　琢磨

            > 白日依山尽

            （这是一段旁注）

            | 名称 | 数值 |
            | --- | --- |
            | 甲 | 1 |

            ---

            ……

            ……〔12〕

            ## 注释

            [1] 脚注内容 <b>&。
            """;
        const string classical = """
            > 昔者庄周梦为胡蝶（自喻适志）。

            昔者庄周梦为胡蝶，栩栩然胡蝶也（自喻适志与！不知周也）。蘧蘧（qú qú）然周也。

            原注：此明物化之理（又一说）。

            （独立夹注）

            ::: 诗
            其一

            一曲新词酒一杯，
            去年天气旧亭台。
            :::
            """;
        const string drama = """
            ::: 剧本
            〔秋郊，长亭外。〕

            【正宫·端正好】碧云天，黄花地。

            莺莺　今日送君远行。

            HAMLET: To be, or not to be.
            :::
            """;
        var data = new TheoryData<ReadingProfile, string>();
        foreach (var profile in new[] { ReadingProfile.ModernProse, ReadingProfile.Classical, ReadingProfile.Novel,
                     ReadingProfile.Poetry, ReadingProfile.Drama, ReadingProfile.Multilingual })
            foreach (var sample in new[] { modern, classical, drama })
                data.Add(profile, sample);
        return data;
    }

    /// <summary>两处各有一份模板，这里逐块比对，任何一边单独改动都会被发现。</summary>
    [Theory]
    [MemberData(nameof(ParitySamples))]
    public async Task FragmentMatchesTheReaderPageView(ReadingProfile profile, string markdown)
    {
        foreach (var lang in new[] { Script.Hans, Script.Hant })
        {
            var book = SubanFragmentRenderer.ParseBook("一致性", markdown, profile, lang);
            var reader = ReaderView.OfVolume(book, book.Volumes[0].Slug)!;
            var razor = await HostBlocksExtensibilityTests.RenderBlocksAsync(factory.Services, reader.Blocks, reader: reader);
            var fragment = SubanFragmentRenderer.RenderVolume(book, book.Volumes[0]);

            Assert.Equal(Canonical(razor), Canonical(fragment.Html));

            // 表格的分隔符和删节号按约定不在标签内文里，其余各块剥去标签后须与原文逐字一致。
            var expected = string.Concat(reader.Blocks.Where(b => b is not (Table or Elision)).Select(TextFormat.PlainText));
            var html = Regex.Replace(fragment.Html, "<table.*?</table>|<p class=\"elision.*?</p>", "", RegexOptions.Singleline);
            Assert.Equal(expected, PlainOf(html));
        }
    }

    private static string RenderBlocks(params Block[] blocks)
    {
        var book = SubanFragmentRenderer.ParseBook("篇名", "正文", ReadingProfile.ModernProse, Script.Hans);
        return SubanFragmentRenderer.RenderVolume(book, book.Volumes[0] with { Blocks = blocks }).Html;
    }

    private static string PlainOf(string html) =>
        System.Net.WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", ""));

    // Razor 排版留下的标签间空白、空属性和实体写法不同，不影响页面。
    private static string Canonical(string html)
    {
        html = Regex.Replace(html, @">\s+<", "><");
        html = Regex.Replace(html, @"class=""([^""]*?)\s+""", "class=\"$1\"");
        html = Regex.Replace(html, @" (?:data-[a-z]+|class|lang)=""""", "");
        return System.Net.WebUtility.HtmlDecode(html).Trim();
    }
}
