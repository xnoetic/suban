using Suban;
using Xunit;

namespace Suban.Tests;

public sealed class TypographyFeaturesTests
{
    [Fact]
    public void ModernTypography_ClassifiesHistoryRubricsAndQuoteCiteZeroOffset()
    {
        var hCard = new Heading("p1", 3, "相关史事：商鞅变法");
        var hMethod = new Heading("p2", 3, "材料研读");
        var hThink = new Heading("p3", 3, "问题思考");
        var hEx = new Heading("p4", 2, "课后活动");

        Assert.Equal("card", ReaderView.ClassifyModernRubric(hCard)?.Kind);
        Assert.Equal("method", ReaderView.ClassifyModernRubric(hMethod)?.Kind);
        Assert.Equal("think", ReaderView.ClassifyModernRubric(hThink)?.Kind);
        Assert.Equal("exercise", ReaderView.ClassifyModernRubric(hEx)?.Kind);

        var cite = ReaderView.ClassifyModernParagraph("——《史记·商君列传》", nextIsTable: false, prevIsTable: false);
        Assert.Equal("quote-cite", cite.Kind);
        Assert.Equal("——《史记·商君列传》", cite.Lead + cite.Rest);
    }

    [Fact]
    public void NovelTypography_SplitsCoupletHeadingAndLeads()
    {
        var h = ReaderView.SplitNovelHeading("第二十三回　西厢记妙词通戏语　牡丹亭艳曲警芳心");
        Assert.NotNull(h);
        Assert.Equal("第二十三回", h.Number);
        Assert.Equal("西厢记妙词通戏语", h.FirstLine);
        Assert.Equal("牡丹亭艳曲警芳心", h.SecondLine);

        Assert.Equal("chapter-end", ReaderView.ClassifyNovelParagraph("欲知后事如何，且听下回分解。", nextIsVerse: false));
    }

    [Fact]
    public void ScriptConversion_PreservesRuneCountAcrossStanzasAndDrama()
    {
        var scripts = ScriptTables.LoadDefault();

        var md = """
# 蝶恋花

花褪残红青杏小。
燕子飞时，绿水人家绕。
""";
        var vol = TextFormat.ReadLiteraryVolume("ci", "蝶恋花", md, ReadingProfile.Poetry);
        var book = new Book("ci", "诗词", "东坡乐府", "苏轼", "花褪残红", "", "")
        {
            Era = "宋",
            Original = Script.Hans,
            Profile = ReadingProfile.Poetry,
            Cover = Covers.ForWork("ci", "东坡乐府", "xuan"),
            Volumes = [vol],
        };

        var hans = book.In(Script.Hans, scripts);
        var hant = book.In(Script.Hant, scripts);

        Assert.Equal(hans.Volumes[0].Runes.Length, hant.Volumes[0].Runes.Length);
        Assert.Contains("殘紅", hant.Volumes[0].Plain);
    }

    [Fact]
    public void Finder_LocatesQuotedPassageIgnoringPunctuation()
    {
        var scripts = ScriptTables.LoadDefault();
        var texts = new Dictionary<string, string>
        {
            ["zhuangzi/full.md"] = "# 庄子 齐物论\n\n昔者庄周梦为胡蝶，栩栩然胡蝶也。俄然觉，则蘧蘧然周也。",
        };
        var catalog = new List<Book>
        {
            new("zhuangzi", "诸子", "庄子", "庄周", "昔者庄周梦为胡蝶", "", "")
            {
                Era = "战国",
                Original = Script.Hans,
                Cover = Covers.ForWork("zhuangzi", "庄子", "song"),
            },
        };

        var libs = Library.Load(catalog, texts, scripts);
        var finder = new Finder(libs[Script.Hans], scripts);
        var results = finder.Find("庄周梦为胡蝶栩栩然", null);
        var hit = Assert.Single(Assert.Single(results).Hits);
        Assert.Equal("zhuangzi", hit.Book);
        Assert.True(hit.Part[0] < hit.Part[1]);
    }

    [Fact]
    public void ParallelTracks_BuildsEnZhMetaForMultilingualVolume()
    {
        var demo = new DemoLibrary();
        var shakespeare = demo.Find("shakespeare", Script.Hans)!;
        var view = ReaderView.OfVolume(shakespeare, "sonnet-18")!;

        Assert.True(view.HasParallel);
        Assert.Equal(ReadingProfile.Multilingual, view.Profile);
        Assert.NotNull(view.Meta.Parallel);
        Assert.True(view.Meta.Parallel!.DefaultOn);
        var track = Assert.Single(view.Meta.Parallel!.Tracks);
        Assert.Equal(ParallelProfiles.EnZh, track.Profile);
        Assert.Equal(2, track.Entries.Count);
    }

    [Fact]
    public void ParallelTracks_AlignsVolumeTitleHeadingsTablesAndConvertsToHant()
    {
        var scripts = ScriptTables.LoadDefault();
        var texts = new Dictionary<string, string>
        {
            ["sys-demo/full/01.md"] = """
                # 系统方法 Part I. Foundations・Chapter 1. Control

                ## Basic principle

                A simple system responds to every disturbance with a matching action.

                | Situation | Action |
                | --- | --- |
                | Drift | Adjust course |
                | Noise | Filter signal |

                ### Summary

                Keep the loop closed.
                """,
            ["sys-demo/parallel/zh.md"] = """
                # 系统方法 · 中文译文

                - 轨道：中文译文
                - 副标：逐段对译
                - 语对：en-zh
                - 语言：zh-Hans
                - 原字：zh-Hans
                - 对齐：paragraph

                ## 01

                - 标题：第一部分 基础・第 1 章 控制

                ## 01::Basic principle

                - 标题：基本原理

                简单的系统会以对应的动作回应每一次扰动。

                | 情形 | 做法 |
                | --- | --- |
                | 偏移 | 调整航向 |
                | 噪声 | 过滤信号 |

                ## 01::Summary

                - 标题：小结

                保持回路闭合。
                """,
        };
        var catalog = new List<Book>
        {
            new("sys-demo", "工程", "系统方法", "Author", "matching action", "简介", "来源")
            {
                Era = "现代",
                Original = Script.Hans,
                Cover = Covers.ForWork("sys-demo", "系统方法", "xuan"),
            },
        };

        var libs = Library.Load(catalog, texts, scripts);
        var hansBook = libs[Script.Hans].Find("sys-demo")!;
        var hantBook = libs[Script.Hant].Find("sys-demo")!;

        var hansView = ReaderView.OfVolume(hansBook, "01")!;
        var hantView = ReaderView.OfVolume(hantBook, "01")!;

        Assert.True(hansView.Meta.Parallel!.DefaultOn);
        var hansTrack = Assert.Single(hansView.Meta.Parallel.Tracks);
        Assert.Equal("第一部分 基础・第 1 章 控制", hansTrack.VolumeTitle);
        Assert.Equal(2, hansTrack.Headings!.Count);
        Assert.Equal("基本原理", hansTrack.Headings["p1"]);
        Assert.Equal("小结", hansTrack.Headings["p2"]);
        Assert.Equal(3, hansTrack.Entries.Count);
        var tableEntry = hansTrack.Entries[1];
        Assert.Empty(tableEntry.Texts);
        Assert.Equal(3, tableEntry.Rows!.Count);
        Assert.Equal(["偏移", "调整航向"], tableEntry.Rows[1]);

        var hantTrack = Assert.Single(hantView.Meta.Parallel!.Tracks);
        Assert.Equal("第一部分 基礎・第 1 章 控制", hantTrack.VolumeTitle);
        Assert.Equal("調整航向", hantTrack.Entries[1].Rows![1][1]);
        Assert.Equal("保持回路閉合。", hantTrack.Entries[2].Texts[0]);
    }

    [Fact]
    public void ParallelTracks_DetectsFrenchAndGermanSourceLabelsAndDefaultsOn()
    {
        var scripts = ScriptTables.LoadDefault();
        var catalog = new List<Book>
        {
            new("fr-demo", "经济", "法文示例", "作者", "Ce qu'on voit", "简介", "来源")
            {
                Era = "19世纪",
                Original = Script.Hans,
                Cover = Covers.ForWork("fr-demo", "法文示例", "xuan"),
            },
            new("de-demo", "经济", "德文示例", "作者", "Die Wirtschaft", "简介", "来源")
            {
                Era = "19世纪",
                Original = Script.Hans,
                Cover = Covers.ForWork("de-demo", "德文示例", "song"),
            },
        };
        var texts = new Dictionary<string, string>
        {
            ["fr-demo/full.md"] = """
                # 法文示例 全文

                Ce qu'on voit et ce qu'on ne voit pas dans les échanges économiques pour une société libre et prospère.
                """,
            ["fr-demo/parallel/zh.md"] = """
                # 法文示例 · 中文译文

                - 轨道：中文译文
                - 语言：zh-Hans
                - 原字：zh-Hans
                - 对齐：paragraph

                ## full

                在自由而繁荣的社会里，经济交换中看得见的与看不见的。
                """,
            ["de-demo/full.md"] = """
                # 德文示例 全文

                Die Wirtschaft und die Güter für den menschlichen Bedarf werden nicht durch Zufall, sondern durch Überlegung geordnet.
                """,
            ["de-demo/parallel/zh.md"] = """
                # 德文示例 · 中文译文

                - 轨道：中文译文
                - 语言：zh-Hans
                - 原字：zh-Hans
                - 对齐：paragraph

                ## full

                满足人类需求的经济与财货并非出于偶然，而是通过思虑加以安排。
                """,
        };

        var libs = Library.Load(catalog, texts, scripts);
        var frView = ReaderView.OfVolume(libs[Script.Hans].Find("fr-demo")!, "full")!;
        var deView = ReaderView.OfVolume(libs[Script.Hans].Find("de-demo")!, "full")!;

        Assert.True(frView.Meta.Parallel!.DefaultOn);
        Assert.Equal(("Français", "fr"), (frView.Meta.Parallel.SourceLabel, frView.Meta.Parallel.SourceLang));
        Assert.True(deView.Meta.Parallel!.DefaultOn);
        Assert.Equal(("Deutsch", "de"), (deView.Meta.Parallel.SourceLabel, deView.Meta.Parallel.SourceLang));
    }

    [Fact]
    public void ParallelTracks_KeepsBackwardCompatWithoutTablesAndRejectsBadTableShape()
    {
        var scripts = ScriptTables.LoadDefault();
        var bookMd = """
            # 简论 卷一

            ## 第一节

            第一段正文。

            | 甲 | 乙 |
            | --- | --- |
            | 东 | 木 |

            第二段正文。
            """;
        var catalog = new List<Book>
        {
            new("cn-demo", "诸子", "简论", "古人", "第一段正文", "简介", "来源")
            {
                Era = "战国",
                Original = Script.Hans,
                Cover = Covers.ForWork("cn-demo", "简论", "xuan"),
            },
        };

        // 不含表格译文的旧格式依然通过，且中文书 DefaultOn 为 false
        var compat = Library.Load(catalog, new Dictionary<string, string>
        {
            ["cn-demo/full/01.md"] = bookMd,
            ["cn-demo/parallel/zh.md"] = """
                # 简论 · 白话

                - 轨道：白话
                - 对齐：paragraph

                ## 01::第一节

                第一段白话。

                第二段白话。
                """,
        }, scripts);
        var cnView = ReaderView.OfVolume(compat[Script.Hans].Find("cn-demo")!, "01")!;
        Assert.False(cnView.Meta.Parallel!.DefaultOn);
        Assert.Equal(2, cnView.Meta.Parallel.Tracks[0].Entries.Count);

        // 译文表格行数不符时直接报错拒绝加载
        Assert.Throws<InvalidDataException>(() => Library.Load(catalog, new Dictionary<string, string>
        {
            ["cn-demo/full/01.md"] = bookMd,
            ["cn-demo/parallel/zh.md"] = """
                # 简论 · 白话

                - 轨道：白话
                - 对齐：paragraph

                ## 01::第一节

                第一段白话。

                | 甲 | 乙 |
                | --- | --- |

                第二段白话。
                """,
        }, scripts));
    }

    [Fact]
    public void MathSyntax_DetectsAndRendersInlineFormulasSafely()
    {
        Assert.True(MathSyntax.HasMath("能量 $E = mc^2$ 守恒"));
        var rendered = MathSyntax.RenderInline("能量 $E = mc^2$ 守恒", System.Text.Encodings.Web.HtmlEncoder.Default);
        Assert.Contains("math-inline", rendered);
        Assert.Contains("E = mc^2", rendered);
    }

    [Theory]
    [InlineData("The project's cost of US$6 billion is too low. Analysts estimate it would cost about US$100 billion overall.")]
    [InlineData("The cost of $6 billion is too low for it to be successful. NASA believes it would cost about $100 billion.")]
    [InlineData("Tickets: Adults $____, Students $____, Children under 12 $5, Children under 5 free")]
    [InlineData("Tickets: Adults US$____, Students US$____, Children US$5")]
    [InlineData("Admission costs $5-$10 per person, or HK$50/AU$10 for groups.")]
    [InlineData("花了 $50 元，总共 $100 元。")]
    public void MathSyntax_DoesNotTreatCurrencyOrBlankRangesAsInlineMath(string text)
    {
        Assert.False(MathSyntax.HasMath(text));
        Assert.Empty(MathSyntax.FindSpans(text));
    }

    [Theory]
    [InlineData(@"a-7=$\frac{1}{a}$7；", @"\frac{1}{a}")]
    [InlineData(@"北纬 $39^\circ$54'27''", @"39^\circ")]
    [InlineData(@"（$\frac{3}{4}$2）和 $x$2", @"\frac{3}{4}¦x")]
    [InlineData(@"规定，$0! = 1$。", "0! = 1")]
    public void MathSyntax_KeepsFormulasFollowedByDigitsAndFactorials(string text, string expected) =>
        Assert.Equal(expected, string.Join('¦', MathSyntax.FindSpans(text).Select(s => s.Tex)));

    [Fact]
    public void MathSyntax_StillMatchesRealInlineMathAfterCurrencyAmounts()
    {
        var text = "The fee is US$50 (where $x = 2$ and $y = 50 mol$).";
        var spans = MathSyntax.FindSpans(text);
        Assert.Equal(2, spans.Count);
        Assert.Equal("x = 2", spans[0].Tex);
        Assert.Equal("y = 50 mol", spans[1].Tex);

        var mixed = "Price is $5-$10 ($a + b = c$), and $\\text{cost} = \\$6 + \\$100$.";
        var mixedSpans = MathSyntax.FindSpans(mixed);
        Assert.Equal(2, mixedSpans.Count);
        Assert.Equal("a + b = c", mixedSpans[0].Tex);
        Assert.Equal(@"\text{cost} = \$6 + \$100", mixedSpans[1].Tex);
    }

    private sealed record ProbeCustomBlock(string Value, bool SameScriptSeen) : CustomBlock
    {
        public override CustomBlock ConvertScript(Func<string, string> convertText, Func<string, string> convertUi, bool sameScript = false) =>
            this with { Value = sameScript ? Value : convertText(Value), SameScriptSeen = sameScript };
    }

    [Fact]
    public void InterpunctIsNotKanaSoChineseLinesStillConvert()
    {
        var scripts = ScriptTables.LoadDefault();
        Assert.Equal("第一至十回・第一回　宴桃园豪杰三结义", scripts.Convert("第一至十回・第一回　宴桃園豪傑三結義", Script.Hans));
        Assert.Equal("東京の駅・図書館", scripts.Convert("東京の駅・図書館", Script.Hans)); // 真有假名的日语原句照旧不动
    }

    [Fact]
    public void BookBriefAndCustomBlockSameScriptFlagConvertProperly()
    {
        var scripts = ScriptTables.LoadDefault();
        var vol = TextFormat.ReadVolume("01.md", "# 简测 卷一\n\n花褪残红。", notesInline: false);
        var blocks = vol.Blocks.Append(new ProbeCustomBlock("残红", false)).ToList();
        var book = new Book("demo", "诗词", "东坡乐府", "苏轼", "花褪残红", "简介", "来源")
        {
            Era = "宋",
            Original = Script.Hans,
            Brief = "记录苏轼残红春景词作。",
            Cover = Covers.ForWork("demo", "东坡乐府", "xuan"),
            Volumes = [vol with { Blocks = blocks }],
        };

        var hans = book.In(Script.Hans, scripts);
        var hant = book.In(Script.Hant, scripts);

        Assert.Equal("记录苏轼残红春景词作。", hans.Brief);
        Assert.Contains("殘紅", hant.Brief);

        var hansProbe = hans.Volumes[0].Blocks.OfType<ProbeCustomBlock>().Single();
        var hantProbe = hant.Volumes[0].Blocks.OfType<ProbeCustomBlock>().Single();
        Assert.True(hansProbe.SameScriptSeen);
        Assert.Equal("残红", hansProbe.Value);
        Assert.False(hantProbe.SameScriptSeen);
        Assert.Equal("殘紅", hantProbe.Value);
    }

    [Fact]
    public void StanzaBlocksAnchorVariantsAndCrossReferences()
    {
        var scripts = ScriptTables.LoadDefault();
        var texts = new Dictionary<string, string>
        {
            ["poem-demo/full/01.md"] = """
                # 诗测 卷一

                ::: 诗

                干神顺足亦非常，论此非常不可当。
                生旺相兼临贵格，定知君侧理阴阳。

                :::
                """,
            ["poem-demo/variants.tsv"] = "卷\t前文\t底本\t對校本\t後文\t判斷\t依據\n卷一\t定知君侧\t理\t立\t阴阳\t底本是\t韵脚从底本。",
            ["yijing/full/01.md"] = "# 易经 卷一\n\n阴阳之道。",
        };
        var catalog = new List<Book>
        {
            new("poem-demo", "命理", "诗测", "古人", "干神顺足", "简介", "来源")
            {
                Era = "宋",
                Original = Script.Hans,
                Cover = Covers.ForWork("poem-demo", "诗测", "xuan"),
            },
            new("yijing", "易学", "易经", "古人", "阴阳", "简介", "来源")
            {
                Era = "先秦",
                Original = Script.Hans,
                Cover = Covers.ForWork("yijing", "易经", "xuan"),
            },
        };

        var libraries = Library.Load(catalog, texts, scripts);
        var stanza = Assert.Single(libraries[Script.Hans].Find("poem-demo")!.Volumes[0].Blocks.OfType<Stanza>());
        var finders = new Dictionary<string, Finder>
        {
            [Script.Hans] = new(libraries[Script.Hans], scripts),
            [Script.Hant] = new(libraries[Script.Hant], scripts),
        };
        var links = new[] { new Link("poem-demo", "yijing", "阴阳", "引阴阳", 1) };

        var indices = AnnotationIndex.Build(libraries, texts, links, finders, scripts);
        var page = indices[Script.Hans].ForVolume("poem-demo", "01");

        var variant = Assert.Single(page.Variants);
        Assert.True(variant.Anchored);
        Assert.Equal(stanza.At, variant.BlockAt);
        var spans = page.SpansByBlockAt[stanza.At];
        Assert.Contains(spans, s => s.Kind == InlineMarkKind.Variant && s.Id == variant.Id);
        Assert.Contains(spans, s => s.Kind == InlineMarkKind.CrossRef);
    }
}
