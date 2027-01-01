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
    [InlineData(ReadingProfile.Classical)]
    [InlineData(ReadingProfile.Novel)]
    [InlineData(ReadingProfile.Poetry)]
    [InlineData(ReadingProfile.Drama)]
    [InlineData(ReadingProfile.Multilingual)]
    public void AllProfiles_SupportSingleNewlineAndBlankLineFootnoteSections(ReadingProfile profile)
    {
        // 紧贴单换行连写 ①…\n②…（无空行分段）及条内多行续写，是古籍与诗词注释最常见的底稿写法
        var md = profile switch
        {
            ReadingProfile.Poetry => """
                # 游山诗

                松风入幽径①，
                鹤影过寒潭②。

                （旁注：颔联写山中清景。）

                ## 注释

                ① 〔幽径〕幽静的小路。
                此处化用唐人诗意。
                ②〔寒潭〕清冷的深潭。
                """,
            ReadingProfile.Drama => """
                # 山亭记 第一折

                〔末上，云〕

                【仙吕·点绛唇】孤帆远映碧山①，晚风轻送归舟②。

                旁注：此曲写江上暮色。

                ## 注释

                ① 〔碧山〕青翠的山峦。
                ② 〔归舟〕返航的小船。
                """,
            ReadingProfile.Multilingual => """
                # Selected Notes

                Arma virumque① cano, Troiae② qui primus ab oris.

                ## Footnotes

                ① 〔virumque〕and the man.
                ② 〔Troiae〕of Troy.
                """,
            _ => """
                # 笔记 第一回　访故友山亭烹茗

                生行至山亭①，见老僧烹茗②。欲知后事如何，且听下回分解。

                （注：此处山亭在城南。）

                ## 注解

                ① 〔山亭〕山间凉亭。
                ② 〔烹茗〕煮茶。
                """,
        };

        var vol = TextFormat.ReadLiteraryVolume("01", "第一篇", md, profile);
        var book = MakeBook($"lit-{profile}", "清", profile, vol, enableFootnotes: true);
        var view = ReaderView.OfVolume(book, "01", AnnotationIndex.Empty)!;

        Assert.Equal(profile == ReadingProfile.Multilingual ? 2 : 3, view.PageAnnotations.FootnoteList.Count);
        var sec = Assert.Single(view.PageAnnotations.SectionList);
        Assert.Equal(2, sec.Count);
        var numbered = view.PageAnnotations.FootnoteList.Where(f => f.Kind == "footnote").ToList();
        Assert.Equal(["1", "2"], numbered.Select(f => f.DisplayMark));
        Assert.All(numbered, f => Assert.DoesNotContain("②", f.Body));
        if (profile == ReadingProfile.Poetry)
            Assert.Contains("此处化用唐人诗意。", numbered[0].Body);
    }

    [Fact]
    public void MultiSectionVolumes_ScopePeerH2FootnotesWithoutLeakingIntoEarlierEntries()
    {
        // 1. 多篇合卷：前篇无注释节但含 ①，后篇含 ① 与 ## 注释 —— 后篇注释只挂后篇，绝不误挂前篇
        var multiEntryVol = TextFormat.ReadVolume("01.md", """
            # 笔记合集 卷一

            ## 前篇

            其要有二：①务本，②节用。

            ## 后篇

            王公莅任楚中①，政简刑清。

            ## 注释

            ① 〔莅任〕到任就职。
            """, notesInline: false);
        var multiEntryBook = MakeBook("multi-entry", "清", ReadingProfile.Classical, multiEntryVol, enableFootnotes: true);
        var multiEntryView = ReaderView.OfVolume(multiEntryBook, "01")!;
        var entry1Body = multiEntryVol.Blocks[1];
        var entry2Body = multiEntryVol.Blocks[3];
        Assert.Empty(multiEntryView.SpansFor(entry1Body.At));
        Assert.Single(multiEntryView.SpansFor(entry2Body.At), s => s.Kind == InlineMarkKind.Footnote);

        // 2. 单篇分多节、末尾统一附 ## 注释（## 一 含 ①，## 二 含 ②）—— 仍回溯匹配前节 ①
        var splitArticleVol = TextFormat.ReadVolume("02.md", """
            # 单篇分节 卷一

            ## 上节

            松风入幽径①。

            ## 下节

            鹤影过寒潭②。

            ## 注释

            ① 〔幽径〕幽静的小路。
            ② 〔寒潭〕清冷的深潭。
            """, notesInline: false);
        var splitBook = MakeBook("split-art", "清", ReadingProfile.Classical, splitArticleVol, enableFootnotes: true);
        var splitView = ReaderView.OfVolume(splitBook, "02")!;
        Assert.Single(splitView.SpansFor(splitArticleVol.Blocks[1].At), s => s.Kind == InlineMarkKind.Footnote);
        Assert.Single(splitView.SpansFor(splitArticleVol.Blocks[3].At), s => s.Kind == InlineMarkKind.Footnote);
    }

    [Fact]
    public void ExcerptAndScriptConversion_PreserveAbsorbedBlocksTraditionalTagsAndYuanzhu()
    {
        var texts = new Dictionary<string, string>
        {
            ["biji/full/01.md"] = """
                # 笔记示例 卷一

                王公莅任楚中①（学习提示：注意官制）（温馨提示：可对照地理志）（译注：据别本补）。

                （旁注：此句言其初至。）

                原註：繁体底本原註亦保留为古注层。

                （注①：〔莅任〕到任就职。）
                """,
            ["biji/excerpt.md"] = """
                # 笔记示例 节选

                ## 1. 莅任楚中

                [卷一](full/01.md)

                王公莅任楚中①（学习提示：注意官制）（温馨提示：可对照地理志）（译注：据别本补）。

                （旁注：此句言其初至。）

                （注①：〔莅任〕到任就职。）
                """,
        };
        var catalog = new List<Book>
        {
            new("biji", "笔记", "笔记示例", "素版编", "莅任楚中", "简介", "来源")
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
            var fullView = ReaderView.OfVolume(book, "01", indices[lang])!;
            // 简繁两套下，学习提示、温馨提示、译注、旁注、编号注数量完全一致，且「原註：」保留为 yuanzhu
            Assert.Equal(5, fullView.PageAnnotations.FootnoteList.Count);
            Assert.DoesNotContain(fullView.Meta.Layers, l => l.Key == "inote");
            Assert.Contains(fullView.Meta.Layers, l => l.Key == "yuanzhu" && l.Count == 1);
            Assert.Contains(fullView.PageAnnotations.FootnoteList, f => f.Label == "译注");

            // 节选版（OfSection / SliceForExcerpt）保留 AbsorbedSet，已吸收的旁注与局部注不二次渲染成独立古注或夹注
            var secView = ReaderView.OfSection(book, 1, indices[lang])!;
            Assert.Equal(5, secView.PageAnnotations.FootnoteList.Count);
            Assert.Equal(2, secView.PageAnnotations.AbsorbedSet.Count);
            Assert.DoesNotContain(secView.Meta.Layers, l => l.Key is "aside" or "inote");
        }
    }

    [Fact]
    public void Ruby_SupportsCapitalizedProperNounsNotesInlineAndMidWordSearchAndVariants()
    {
        // 1. 专名首字母大写拼音排 ruby，外文重音词、全大写缩写与非汉字代理对（Emoji）不误判为拼音
        Assert.Single(RubySyntax.FindSpans("王公筠苍（Yún cāng）"));
        Assert.Single(RubySyntax.FindSpans("阿房（Ēpáng）宫"));
        Assert.Single(RubySyntax.FindSpans("单于（Chányú）夜遁"));
        Assert.Empty(RubySyntax.FindSpans("街角的咖啡馆（Café）"));
        Assert.Empty(RubySyntax.FindSpans("个人简历（Résumé）"));
        Assert.Empty(RubySyntax.FindSpans("缩写（ÀBC）"));
        Assert.Empty(RubySyntax.FindSpans("笑脸😀（hāhā）"));

        // 2. NotesInline（赋注连写）保留注音括号在赋文内，只切开真正的注文括号，且零字位偏移
        const string fu = "# 赋注示例 卷一\n\n禀清浊（zhuó）兮自然。（清者为阳，浊者为阴。）";
        var fuVol = TextFormat.ReadVolume("01.md", fu, notesInline: true);
        Assert.Equal(2, fuVol.Blocks.Count);
        var fuVerse = Assert.IsType<Verse>(fuVol.Blocks[0]);
        var fuNote = Assert.IsType<Note>(fuVol.Blocks[1]);
        Assert.Equal("禀清浊（zhuó）兮自然。", fuVerse.Text);
        Assert.Equal("（清者为阳，浊者为阴。）", fuNote.Text);

        // 3. 词中嵌有 Ruby 注音时，门面句（Phrase）、全文检索（Finder）、跨书互引与校记定位均不被拼音字母切断，且字位零漂移
        var texts = new Dictionary<string, string>
        {
            ["shi/full/01.md"] = "# 登楼记 卷一\n\n费祎（yī）为相，昔登鹳（guàn）雀楼，临江远眺。",
            ["shi/variants.tsv"] = "卷\t前文\t底本\t對校本\t後文\t判斷\n卷一\t昔登鹳\t雀\t鹊\t楼\t異文\n",
            ["ref/full/01.md"] = "# 诗话 卷一\n\n鹳雀楼在蒲州。",
        };
        var catalog = new List<Book>
        {
            new("shi", "笔记", "登楼记", "素版编", "费祎为相　昔登鹳雀楼", "简介", "来源")
            {
                Era = "清",
                Original = Script.Hans,
                Profile = ReadingProfile.Classical,
                Cover = Covers.ForWork("shi", "登楼记", "song"),
            },
            new("ref", "笔记", "诗话", "素版编", "鹳雀楼在蒲州", "简介", "来源")
            {
                Era = "清",
                Original = Script.Hans,
                Profile = ReadingProfile.Classical,
                Cover = Covers.ForWork("ref", "诗话", "dai"),
            },
        };
        var links = new List<Link> { new("shi", "ref", "鹳雀楼", "引蒲州名楼", 1) };
        var libs = Library.Load(catalog, texts, Scripts);
        var finders = libs.ToDictionary(kv => kv.Key, kv => new Finder(kv.Value, Scripts));
        var hits = finders[Script.Hans].Find("登鹳雀楼", "shi");
        var hit = Assert.Single(Assert.Single(hits).Hits);
        Assert.Contains("登鹳（guàn）雀楼", hit.Text);

        var indices = AnnotationIndex.Build(libs, texts, links, finders, Scripts);
        var ann = indices[Script.Hans].ForVolume("shi", "01");
        var variant = Assert.Single(ann.Variants);
        Assert.True(variant.Anchored);
        // "费祎（yī）为相，昔登鹳（guàn）雀楼" 中「雀」位于 `（guàn）` 之后第 18 个 Rune（下标 18..19）
        var bodyText = ((Paragraph)libs[Script.Hans].Find("shi")!.Volumes[0].Blocks[0]).Text;
        var expectedQueIdx = RunesBefore(bodyText, "雀");
        Assert.Equal((expectedQueIdx, expectedQueIdx + 1), (variant.Start, variant.End));
        Assert.Single(ann.CrossRefs);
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

        // 脱文校记若恰好落在注音字与注音左括号交界处（rb.Open），必须排在隐藏的 <rp> 之外以确保可见
        seq = 0;
        var omitAtOpen = RunesBefore(rubyOnly, "（");
        var htmlOmit = InlineHtmlRenderer.Render(
            rubyOnly,
            [new(omitAtOpen, omitAtOpen, InlineMarkKind.Variant, "v_omit", "omit")],
            Encoder,
            ref seq,
            allowInlineNotes: true,
            allowRuby: true);
        Assert.Contains("蒼<span class=\"vref vref-omit\" data-vid=\"v_omit\">", WebUtility.HtmlDecode(htmlOmit));
        Assert.DoesNotContain("<rp><span class=\"vref", htmlOmit);
        Assert.Equal(rubyOnly, StripHtmlIgnoringUi(htmlOmit));

        // RenderVerse 亦完整支持 Ruby、脚注与宿主夹注名，且句末标点后的 ① 不断到下一分句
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

        seq = 0;
        const string verseNoParen = "王公蒞任楚中。①政簡刑清。";
        var noParenFn = InlineHtmlRenderer.RenderVerse(
            verseNoParen,
            [new(RunesBefore(verseNoParen, "①"), RunesBefore(verseNoParen, "①") + 1, InlineMarkKind.Footnote, "fn1", "num")],
            Encoder,
            ref seq,
            footnotes: fnMap);
        Assert.Contains("楚中。<span class=\"fnref\"", WebUtility.HtmlDecode(noParenFn));
        Assert.Equal(verseNoParen, StripHtmlIgnoringUi(noParenFn));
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
        var open = new List<(string Tag, bool Ui)>();
        var at = 0;
        foreach (Match m in HtmlTags().Matches(html))
        {
            if (!open.Exists(o => o.Ui))
                sb.Append(WebUtility.HtmlDecode(html[at..m.Index]));
            at = m.Index + m.Length;
            var tag = m.Groups["tag"].Value.ToLowerInvariant();
            if (tag is "br" or "img" or "input" or "link" or "meta" || m.Value.EndsWith("/>", StringComparison.Ordinal))
                continue;
            if (m.Groups["end"].Success)
            {
                var idx = open.FindLastIndex(o => o.Tag == tag);
                if (idx >= 0) open.RemoveRange(idx, open.Count - idx);
                continue;
            }
            open.Add((tag, m.Value.Contains("data-ui=\"1\"", StringComparison.Ordinal)));
        }
        if (!open.Exists(o => o.Ui))
            sb.Append(WebUtility.HtmlDecode(html[at..]));
        return sb.ToString();
    }

    [GeneratedRegex("""<(?<end>/)?(?<tag>[a-zA-Z][a-zA-Z0-9]*)(?:[^<>"']|"[^"]*"|'[^']*')*>""", RegexOptions.Singleline)]
    private static partial Regex HtmlTags();

    [GeneratedRegex("""<script type="application/json" id="reader-meta">(.*?)</script>""", RegexOptions.Singleline)]
    private static partial Regex ReaderMetaJson();
}
