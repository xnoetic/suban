using System.Text.Encodings.Web;
using System.Text.Unicode;
using Xunit;

namespace Suban.Tests;

public sealed class EnrichmentMarkdownTests
{
    private static readonly HtmlEncoder Encoder = HtmlEncoder.Create(UnicodeRanges.All);

    [Fact]
    public void GlossInline_RendersBoldItalicCodeDelLinksAndBulletsSafely()
    {
        var raw = """
            • **子（复）初九潜龙勿用**：一阳初生，宜守静存诚。
            - 参见 *旧注*、_旁证_、~~旧误~~ 与 `干支` 及 [说明](/about)。
            - 危险地址 [点击](javascript:alert(1)) 与 <script>alert(1)</script>
            """;

        var html = EnrichmentMarkdown.RenderGlossInline(raw, Encoder);

        Assert.Contains("• <strong>子（复）初九潜龙勿用</strong>：一阳初生，宜守静存诚。", html);
        Assert.Contains("• 参见 <em>旧注</em>、<em>旁证</em>、<del>旧误</del> 与 <code>干支</code> 及 <a href=\"/about\">说明</a>。", html);
        Assert.Contains("• 危险地址 点击 与 &lt;script&gt;alert(1)&lt;/script&gt;", html);
        Assert.DoesNotContain("**", html);
        Assert.DoesNotContain("javascript:", html);
        Assert.DoesNotContain("<script>", html);
    }

    [Fact]
    public void GlossInline_PreservesSnakeCaseAndCodeInternals()
    {
        var html = EnrichmentMarkdown.RenderGlossInline("参见 `foo_bar*baz` 与 foo_bar_baz 及 \\*原样星号\\*", Encoder);

        Assert.Contains("<code>foo_bar*baz</code>", html);
        Assert.Contains("foo_bar_baz", html);
        Assert.Contains("*原样星号*", html);
        Assert.DoesNotContain("<em>", html);
    }

    [Fact]
    public void CommentaryInline_RendersBoldAndListMarkerWithoutCorruptingVariantGlyphComposition()
    {
        var titleHtml = EnrichmentMarkdown.RenderCommentaryInline("**第一回　示例回目**", Encoder);
        Assert.Equal("<strong>第一回&#x3000;示例回目</strong>", titleHtml);

        var bulletHtml = EnrichmentMarkdown.RenderCommentaryInline("- 讀書須先看正文，再參諸家注疏。", Encoder);
        Assert.Equal("· 讀書須先看正文，再參諸家注疏。", bulletHtml);

        // 古籍异体组字记号 [示*以] 後 [黃*人] 中的单星号不可误判为斜体
        var variantHtml = EnrichmentMarkdown.RenderCommentaryInline("百般引喻[示*以]後[黃*人]帝岐伯之問", Encoder);
        Assert.Equal("百般引喻[示*以]後[黃*人]帝岐伯之問", variantHtml);
        Assert.DoesNotContain("<em>", variantHtml);
    }

    [Fact]
    public void FragmentRenderer_RendersGlossInlineMarkdown()
    {
        var book = SubanFragmentRenderer.ParseBook("示例", "## 第一章\n\n原文一则。\n", ReadingProfile.Classical, Script.Hans);
        var vol = book.Volumes[0];
        var withGloss = book with
        {
            Volumes =
            [
                vol with
                {
                    Blocks =
                    [
                        vol.Blocks[0],
                        new Gloss(["• **要点一**：以原文为准。"], "示例说明", "来源"),
                        .. vol.Blocks.Skip(1),
                    ],
                },
            ],
        };

        var rendered = SubanFragmentRenderer.RenderVolume(withGloss, withGloss.Volumes[0]);
        Assert.Contains("<p>• <strong>要点一</strong>：以原文为准。</p>", rendered.Html);
        Assert.DoesNotContain("**要点一**", rendered.Html);
    }
}
