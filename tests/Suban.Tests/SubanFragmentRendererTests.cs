using System.Text.RegularExpressions;
using Xunit;

namespace Suban.Tests;

public sealed class SubanFragmentRendererTests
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
}
