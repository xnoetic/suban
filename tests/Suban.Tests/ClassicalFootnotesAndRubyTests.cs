using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Unicode;
using Microsoft.AspNetCore.Mvc.Testing;
using Suban;
using Xunit;

namespace Suban.Tests;

public sealed partial class ClassicalFootnotesAndRubyTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly ScriptTables Scripts = ScriptTables.LoadDefault();
    private static readonly HtmlEncoder Encoder = HtmlEncoder.Create(UnicodeRanges.All);

    private static Book MakeBook(
        string id,
        string era,
        ReadingProfile profile,
        Volume volume,
        bool isWork = false,
        bool? enableFootnotes = null,
        bool? enableRuby = null,
        string original = Script.Hans) =>
        new(id, "笔记", "自拟示例", "素版编", "王公", "自拟测试", "示例")
        {
            Era = era,
            Original = original,
            Profile = profile,
            IsWork = isWork,
            EnableTextbookFootnotes = enableFootnotes,
            EnableRuby = enableRuby,
            Cover = Covers.ForWork(id, "自拟示例", "song"),
            Volumes = [volume],
        };

    [Fact]
    public void EnableTextbookFootnotes_KeepsDefaultEraRulesAndAllowsExplicitOverride()
    {
        var vol = TextFormat.ReadVolume("01.md", """
            # 示例 卷一

            王公莅任楚中①。

            ## 注释

            ① 〔莅任〕到任就职。
            """, notesInline: false);

        var classicalDefault = MakeBook("c-def", "清", ReadingProfile.Classical, vol);
        Assert.False(classicalDefault.UsesTextbookFootnotes);
        Assert.Empty(TextbookFootnotes.Extract(classicalDefault, vol).Footnotes);

        var workDefault = MakeBook("w-def", "现代", ReadingProfile.ModernProse, vol, isWork: true);
        Assert.False(workDefault.UsesTextbookFootnotes);
        Assert.Empty(TextbookFootnotes.Extract(workDefault, vol).Footnotes);

        var modernDefault = MakeBook("m-def", "现代", ReadingProfile.ModernProse, vol);
        Assert.True(modernDefault.UsesTextbookFootnotes);
        Assert.Single(TextbookFootnotes.Extract(modernDefault, vol).Footnotes);

        var republicanDefault = MakeBook("r-def", "民国", ReadingProfile.ModernProse, vol);
        Assert.True(republicanDefault.UsesTextbookFootnotes);
        Assert.Single(TextbookFootnotes.Extract(republicanDefault, vol).Footnotes);

        var modernOptOut = MakeBook("m-off", "现代", ReadingProfile.ModernProse, vol, enableFootnotes: false);
        Assert.False(modernOptOut.UsesTextbookFootnotes);
        Assert.Empty(TextbookFootnotes.Extract(modernOptOut, vol).Footnotes);

        var classicalOptIn = MakeBook("c-on", "清", ReadingProfile.Classical, vol, enableFootnotes: true);
        Assert.True(classicalOptIn.UsesTextbookFootnotes);
        Assert.Single(TextbookFootnotes.Extract(classicalOptIn, vol).Footnotes);

        var workOptIn = MakeBook("w-on", "清", ReadingProfile.Classical, vol, isWork: true, enableFootnotes: true);
        Assert.True(workOptIn.UsesTextbookFootnotes);
        var view = ReaderView.OfVolume(workOptIn, "01")!;
        Assert.Single(view.PageAnnotations.FootnoteList);
        Assert.Single(view.Meta.Footnotes!);
    }

    [Theory]
    [InlineData("注释", Script.Hans)]
    [InlineData("註釋", Script.Hant)]
    [InlineData("注釋", Script.Hant)]
    public void ClassicalVolume_ExtractsH2FootnotesSideNotesAndPreservesYuanzhu(string notesHeading, string lang)
    {
        var md = $"""
            # 示例 卷一

            王公筠苍（yún cāng）①，莅任楚中（今湖北地）②（提示：注意官名）。

            （旁注：此段仿笔记体自拟。）

            旁注：纯文本旁注也应挂接于前段。

            原注：此处原注须保留在古注层。

            ## {notesHeading}

            ① 〔筠苍〕表字，示例自拟。

            ②〔莅任〕到任就职（旧时官场用语）。
            """;

        var vol = TextFormat.ReadVolume("01.md", md, notesInline: false);
        var book = MakeBook("classical-fn", "清", ReadingProfile.Classical, vol, enableFootnotes: true)
            .In(lang, Scripts);

        // 不传 AnnotationIndex 时，ReaderView.OfVolume 亦自动装配编号脚注与旁注元数据
        var view = ReaderView.OfVolume(book, "01")!;
        Assert.Equal(5, view.PageAnnotations.FootnoteList.Count);
        Assert.Single(view.PageAnnotations.SectionList);

        var body = Assert.IsType<Paragraph>(view.Volume.Blocks[0]);
        var asideSide = Assert.IsType<Note>(view.Volume.Blocks[1]);
        var plainSide = Assert.IsType<Paragraph>(view.Volume.Blocks[2]);
        var yuanzhu = Assert.IsType<Note>(view.Volume.Blocks[3]);

        // 正文同时挂着 2 条编号脚注、1 条行内提示、2 条段后旁注
        var bodySpans = view.SpansFor(body.At);
        Assert.Equal(2, bodySpans.Count(s => s.Kind == InlineMarkKind.Footnote && s.SubKind == "num"));
        Assert.Single(bodySpans, s => s.Kind == InlineMarkKind.Footnote && s.SubKind == "side");
        Assert.Equal(2, view.AttachedFootnotesFor(body.At).Count);

        // 两条旁注段被吸收，而古典「原注：」完整保留为古注段
        Assert.True(view.IsAbsorbedFootnoteBlock(asideSide.At));
        Assert.True(view.IsAbsorbedFootnoteBlock(plainSide.At));
        Assert.False(view.IsAbsorbedFootnoteBlock(yuanzhu.At));

        // 古典文体图层名不带「课下/教材」字样，且「夹注」计数不误算注音、旁注与已吸收注释节
        var fnLayer = Assert.Single(view.Meta.Layers, l => l.Key == "footnote");
        Assert.Equal("注释", fnLayer.Label);
        Assert.Equal(2, fnLayer.Count);

        var marginLayer = Assert.Single(view.Meta.Layers, l => l.Key == "margin");
        Assert.Equal("旁注提示", marginLayer.Label);
        Assert.Equal(3, marginLayer.Count);

        Assert.Contains(view.Meta.Layers, l => l.Key == "yuanzhu" && l.Count == 1);
        var inoteLayer = Assert.Single(view.Meta.Layers, l => l.Key == "inote");
        Assert.Equal(1, inoteLayer.Count);

        // 零字位偏移：所有块在整卷 Plain 中的切片逐字一致
        foreach (var blk in view.Volume.Blocks.Where(b => b.At >= 0))
        {
            var plain = TextFormat.PlainText(blk);
            Assert.Equal(plain, string.Concat(view.Volume.Plain.EnumerateRunes().Skip(blk.At).Take(TextFormat.Count(plain))));
        }
    }

    [Theory]
    [InlineData(ReadingProfile.Novel)]
    [InlineData(ReadingProfile.Poetry)]
    [InlineData(ReadingProfile.Drama)]
    public void LiteraryProfiles_SupportH2FootnoteSectionsWhenEnabled(ReadingProfile profile)
    {
        var md = profile switch
        {
            ReadingProfile.Poetry => """
                # 游山诗

                松风入幽径①，
                鹤影过寒潭②。

                ## 注释

                ① 〔幽径〕幽静的小路。

                ② 〔寒潭〕清冷的深潭。
                """,
            ReadingProfile.Drama => """
                # 山亭记 第一折

                〔末上，云〕

                【仙吕·点绛唇】孤帆远映碧山①，晚风轻送归舟②。

                ## 注释

                ① 〔碧山〕青翠的山峦。

                ② 〔归舟〕返航的小船。
                """,
            _ => """
                # 笔记 第一回　访故友山亭烹茗

                生行至山亭①，见老僧烹茗②。欲知后事如何，且听下回分解。

                ## 注释

                ① 〔山亭〕山间凉亭。

                ② 〔烹茗〕煮茶。
                """,
        };

        var vol = TextFormat.ReadLiteraryVolume("01", "第一篇", md, profile);
        var book = MakeBook($"lit-{profile}", "清", profile, vol, enableFootnotes: true);
        var view = ReaderView.OfVolume(book, "01")!;

        Assert.Equal(2, view.PageAnnotations.FootnoteList.Count);
        Assert.Single(view.PageAnnotations.SectionList);
        Assert.Equal(["1", "2"], view.PageAnnotations.FootnoteList.Select(f => f.DisplayMark));
    }

    [Fact]
    public void AnnotationIndexAndParallelTracks_HonorExplicitFootnotesOnClassicalBook()
    {
        var texts = new Dictionary<string, string>
        {
            ["biji/full/01.md"] = """
                # 笔记示例 卷一

                ## 考亭

                王公莅任楚中①，政简刑清。

                （旁注：此句言其为政宽厚。）

                ## 注释

                ① 〔莅任〕到任就职。
                """,
            ["biji/parallel/zh.md"] = """
                # 笔记示例 · 白话

                - 轨道：白话
                - 对齐：paragraph

                ## 01::考亭

                王公到楚地赴任，政务简明，刑罚清平。
                """,
        };
        var catalog = new List<Book>
        {
            new("biji", "笔记", "笔记示例", "素版编", "政简刑清", "简介", "来源")
            {
                Era = "清",
                Original = Script.Hans,
                Profile = ReadingProfile.Classical,
                EnableTextbookFootnotes = true,
                Cover = Covers.ForWork("biji", "笔记示例", "song"),
            },
        };

        var libs = Library.Load(catalog, texts, Scripts);
        var finders = new Dictionary<string, Finder>
        {
            [Script.Hans] = new(libs[Script.Hans], Scripts),
            [Script.Hant] = new(libs[Script.Hant], Scripts),
        };
        var indices = AnnotationIndex.Build(libs, texts, [], finders, Scripts);

        foreach (var lang in new[] { Script.Hans, Script.Hant })
        {
            var book = libs[lang].Find("biji")!;
            var view = ReaderView.OfVolume(book, "01", indices[lang])!;
            Assert.Equal(2, view.PageAnnotations.FootnoteList.Count);
            Assert.Single(view.PageAnnotations.SectionList);
            Assert.NotNull(view.Meta.Parallel);
            var entry = Assert.Single(Assert.Single(view.Meta.Parallel!.Tracks).Entries);
            Assert.Single(entry.BlockAts);
        }
    }

    [Fact]
    public void InlineHtmlRenderer_RubyWinsOverInlineParenAndCoexistsWithInlineNotesAndFootnotes()
    {
        var seq = 0;
        const string rubyOnly = "王公筠蒼（yún cāng），蒞任楚中。";
        var htmlOnly = InlineHtmlRenderer.Render(rubyOnly, [], Encoder, ref seq, allowInlineNotes: true, allowRuby: true);
        Assert.Contains("<ruby>筠蒼<rp>（</rp><rt>yún cāng</rt><rp>）</rp></ruby>", htmlOnly);
        Assert.DoesNotContain("class=\"inote\"", htmlOnly);
        Assert.Equal(rubyOnly, StripHtmlIgnoringUi(htmlOnly));

        seq = 0;
        const string mixed = "王公筠蒼（yún cāng）①，見𬶋（héng）（一种鱼名）（旁注：见古志）。";
        var fnNum = new FootnoteItem("fn1", "footnote", "footnote", "zhe", "①", "1", "注释", "①", "筠蒼", "表字。", 100, 0);
        var fnSide = new FootnoteItem("fn2", "margin", "margin", "dai", "旁注", "旁注", "旁注", null, null, "见古志。", -1, 0);
        var fnMap = new Dictionary<string, FootnoteItem> { ["fn1"] = fnNum, ["fn2"] = fnSide };

        var numStart = RunesBefore(mixed, "①");
        var sideStart = RunesBefore(mixed, "（旁注：见古志）");
        var sideEnd = sideStart + "（旁注：见古志）".EnumerateRunes().Count();
        var baseVarStart = RunesBefore(mixed, "筠");
        TextSpan[] spans =
        [
            new(baseVarStart, baseVarStart + 1, InlineMarkKind.Variant, "v1", "base"),
            new(numStart, numStart + 1, InlineMarkKind.Footnote, "fn1", "num"),
            new(sideStart, sideEnd, InlineMarkKind.Footnote, "fn2", "side"),
        ];

        var htmlMixed = InlineHtmlRenderer.Render(mixed, spans, Encoder, ref seq, allowInlineNotes: true, footnotes: fnMap, allowRuby: true);
        var decodedMixed = WebUtility.HtmlDecode(htmlMixed);
        Assert.Contains("<ruby><span class=\"vref\" data-vid=\"v1\" data-vkind=\"base\">筠<button type=\"button\" class=\"vref-pin\" data-ui=\"1\" aria-expanded=\"false\" aria-label=\"查看校勘异文\"></button></span>蒼<rp>（</rp><rt>yún cāng</rt><rp>）</rp></ruby>", decodedMixed);
        Assert.Contains("<ruby>𬶋<rp>（</rp><rt>héng</rt><rp>）</rp></ruby>", decodedMixed);
        Assert.Contains("class=\"inote\"", decodedMixed);
        Assert.Contains("<span class=\"inote-raw\">（一种鱼名）</span>", decodedMixed);
        Assert.Single(Regex.Matches(decodedMixed, "class=\"inote\""));
        Assert.Contains("class=\"fnref\" data-fnid=\"fn1\"", decodedMixed);
        Assert.Contains("class=\"fnref fnref-side\" data-fnid=\"fn2\"", decodedMixed);
        Assert.Equal(mixed, StripHtmlIgnoringUi(htmlMixed));

        // RenderVerse 亦完整支持 Ruby、脚注与宿主夹注名
        seq = 0;
        const string verse = "筠蒼（yún cāng）①，楚中（今湖北地）。";
        var vNumStart = RunesBefore(verse, "①");
        var verseHtml = InlineHtmlRenderer.RenderVerse(
            verse,
            [new(vNumStart, vNumStart + 1, InlineMarkKind.Footnote, "fn1", "num")],
            Encoder,
            ref seq,
            allowInlineNotes: true,
            footnotes: fnMap,
            allowRuby: true,
            inlineNoteLabel: "注释");
        Assert.Contains("<ruby>筠蒼<rp>（</rp><rt>yún cāng</rt><rp>）</rp></ruby>", verseHtml);
        Assert.Contains("data-mark=\"1\"", verseHtml);
        Assert.Contains("aria-label=\"展开注释\"", verseHtml);
        Assert.Equal(verse, StripHtmlIgnoringUi(verseHtml));
    }

    [Fact]
    public void BookEnableRuby_DefaultsOnAndCanBeExplicitlyDisabled()
    {
        var vol = TextFormat.ReadVolume("01.md", "# 示例 卷一\n\n王公筠蒼（yún cāng），蒞任楚中。", notesInline: false);

        var defaultClassical = MakeBook("ruby-on", "清", ReadingProfile.Classical, vol);
        Assert.True(defaultClassical.UsesRuby);
        var defaultView = ReaderView.OfVolume(defaultClassical, "01")!;
        Assert.DoesNotContain(defaultView.Meta.Layers, l => l.Key == "inote");

        var rubyDisabled = MakeBook("ruby-off", "清", ReadingProfile.Classical, vol, enableRuby: false);
        Assert.False(rubyDisabled.UsesRuby);
        var disabledView = ReaderView.OfVolume(rubyDisabled, "01")!;
        var inote = Assert.Single(disabledView.Meta.Layers, l => l.Key == "inote");
        Assert.Equal(1, inote.Count);
    }

    [Theory]
    [InlineData("zh-Hans", "筠苍", "踌躇")]
    [InlineData("zh-Hant", "筠蒼", "躊躇")]
    public async Task ClassicalDemoPage_RendersRubyPopupsFootnotesSideNotesAndZeroOffset(string lang, string expectedName, string expectedWord)
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Accept-Language", lang);
        var html = WebUtility.HtmlDecode(await client.GetStringAsync("/read/biji-demo/01"));

        // 1. 古典文体里的拼音括号排成 <ruby>，非注音括号保留为 .inote
        Assert.Contains($"<ruby>{expectedName}<rp>（</rp><rt>yún cāng</rt><rp>）</rp></ruby>", html);
        Assert.Contains("<ruby>𬶋<rp>（</rp><rt>héng</rt><rp>）</rp></ruby>", html);
        Assert.Contains($"<ruby>{expectedWord}<rp>（</rp><rt>chóuchú</rt><rp>）</rp></ruby>", html);
        Assert.Single(Regex.Matches(html, "class=\"inote\""));
        Assert.Contains("<span class=\"inote-raw\">（今湖北地）</span>", html);

        // 2. 编号脚注、行内提示、段后独立旁注（括号与纯文本）与 ## 注释 折叠区全部生效，原注保持可见古注层
        Assert.Contains("class=\"fnref\" data-fnid=\"fn1\"", html);
        Assert.Contains("class=\"fnref\" data-fnid=\"fn2\"", html);
        Assert.Contains("class=\"fnref fnref-side\"", html);
        Assert.Contains("class=\"fnref fnref-attached\"", html);
        Assert.Contains("class=\"fn-def-block\"", html);
        Assert.Contains("class=\"fn-section\" data-fn-section=\"1\" data-fn-count=\"2\"", html);
        Assert.Contains("data-author=\"yuanzhu\"", html);

        // 3. #reader-meta 元数据与图层计数精确一致
        var metaMatch = ReaderMetaJson().Match(html);
        Assert.True(metaMatch.Success);
        using var doc = JsonDocument.Parse(metaMatch.Groups[1].Value);
        Assert.Equal(5, doc.RootElement.GetProperty("footnotes").GetArrayLength());

        var layers = doc.RootElement.GetProperty("layers").EnumerateArray()
            .ToDictionary(x => x.GetProperty("key").GetString()!, x => (Label: x.GetProperty("label").GetString()!, Count: x.GetProperty("count").GetInt32()));
        Assert.Equal(("注释", 2), layers["footnote"]);
        Assert.Equal(("旁注提示", 3), layers["margin"]);
        Assert.Equal(1, layers["inote"].Count);
        Assert.Equal(1, layers["yuanzhu"].Count);
    }

    private static int RunesBefore(string text, string needle)
    {
        var idx = text.IndexOf(needle, StringComparison.Ordinal);
        Assert.True(idx >= 0, $"未找到「{needle}」");
        return text[..idx].EnumerateRunes().Count();
    }

    private static string StripHtmlIgnoringUi(string html)
    {
        var sb = new StringBuilder(html.Length);
        var depthUi = 0;
        var at = 0;
        foreach (Match m in HtmlTags().Matches(html))
        {
            if (depthUi == 0)
                sb.Append(WebUtility.HtmlDecode(html[at..m.Index]));
            at = m.Index + m.Length;
            var tag = m.Groups["tag"].Value.ToLowerInvariant();
            if (m.Value.EndsWith("/>", StringComparison.Ordinal)) continue;
            if (m.Groups["end"].Success)
            {
                if (depthUi > 0 && tag is "button" or "span") depthUi--;
                continue;
            }
            if (depthUi > 0 || m.Value.Contains("data-ui=\"1\"", StringComparison.Ordinal))
                depthUi++;
        }
        if (depthUi == 0)
            sb.Append(WebUtility.HtmlDecode(html[at..]));
        return sb.ToString();
    }

    [GeneratedRegex("""<(?<end>/)?(?<tag>[a-zA-Z][a-zA-Z0-9]*)(?:[^<>"']|"[^"]*"|'[^']*')*>""", RegexOptions.Singleline)]
    private static partial Regex HtmlTags();

    [GeneratedRegex("""<script type="application/json" id="reader-meta">(.*?)</script>""", RegexOptions.Singleline)]
    private static partial Regex ReaderMetaJson();
}
