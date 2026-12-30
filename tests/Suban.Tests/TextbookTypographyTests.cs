using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Suban;
using Xunit;

namespace Suban.Tests;

public sealed partial class TextbookTypographyTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly ScriptTables Scripts = ScriptTables.LoadDefault();

    private static ModernParagraph Classify(string text) =>
        ReaderView.ClassifyModernParagraph(text, nextIsTable: false, prevIsTable: false);

    private static Volume Read(string body) => TextFormat.ReadVolume("01.md", "# 第一课\n\n" + body, notesInline: false);

    private static Book ModernBook(ScriptPolicy policy, params Block[] blocks) =>
        new("b", "现代", "书", "", "", "", "")
        {
            Era = "现代",
            Original = Script.Hans,
            ScriptPolicy = policy,
            Cover = Covers.ForWork("b", "书", "dai"),
            Volumes = [new Volume("01", "一", [.. TextFormat.Place(blocks)])],
        };

    [Theory]
    [InlineData("method", "预习|阅读提示|通过本节学习，你将知道|本节目标|学习目标|技能训练|Language Goals|Grammar Focus|Pronunciation|语法聚焦|语法与表达|交际与表达")]
    [InlineData("exercise", "思考探究|积累拓展|写作实践|综合性学习|随堂练习|习题|复习题|回顾与思考|小结|动手动脑学物理|自我检测|思考与练习|自我评价|Self Check|自我测试|Review")]
    [InlineData("vocab", "读读写写|Words and Expressions|Vocabulary|生词表|词汇表")]
    [InlineData("card", "补白|名著导读|作者简介|写作指导|阅读与思考|信息技术应用|读一读|科学世界|STS|发展空间|学到了什么|小资料|科学家的故事|与生物学有关的职业|课外阅读|课外读|阅读材料|阅读卡|文化窗|Culture|学习提示")]
    [InlineData("lab", "探究|数学活动|实验与探究|做一做|演示|学生实验|实验探究|想想做做|观察与思考|资料分析|进一步探究|演示实验|活动|DIY|课外实践|综合探究")]
    [InlineData("think", "思考|归纳|观察|观察与猜想|议一议|想一想|想想议议|交流讨论|想一想，议一议|思与学|问题思考")]
    [InlineData("example", "例 1|例题|例题 2|Example 1")]
    public void RubricNamesAcrossSubjectsAreRecognisedInBothScripts(string kind, string names)
    {
        foreach (var name in names.Split('|'))
            foreach (var text in new[] { name, Scripts.Convert(name, Script.Hant) })
                Assert.True(ReaderView.ClassifyModernRubric(new Heading("p1", 3, text))?.Kind == kind,
                    $"「{text}」应归入 {kind}，实为 {ReaderView.ClassifyModernRubric(new Heading("p1", 3, text))?.Kind ?? "无"}");
    }

    [Theory]
    [InlineData("预习①", "预习①", "")]
    [InlineData("探究（2）　光的折射", "探究（2）", "光的折射")]
    [InlineData("例 1　求函数的最大值", "例 1", "求函数的最大值")]
    public void RubricTagSeparatorAndTitleAddUpToTheHeading(string text, string tag, string title)
    {
        var rubric = ReaderView.ClassifyModernRubric(new Heading("p1", 3, text));
        Assert.NotNull(rubric);
        if (rubric.Tag.Length > 0)
        {
            Assert.Equal((tag, title), (rubric.Tag, rubric.Title));
            Assert.Equal(text, rubric.Tag + rubric.Separator + rubric.Title);
        }
    }

    [Theory]
    [InlineData("Vocabulary and grammar")]
    [InlineData("Culture shock")]
    [InlineData("活动性与反应速率")]
    [InlineData("思考者")]
    public void OrdinaryHeadingsThatStartLikeARubricStayHeadings(string text) =>
        Assert.Null(ReaderView.ClassifyModernRubric(new Heading("p1", 3, text)));

    [Theory]
    [InlineData("解：设原来能看到 $d$ 远。", "step", "解：")]
    [InlineData("证明：", "step", "证明：")]
    [InlineData("解法二：连接两点。", "step", "解法二：")]
    [InlineData("put　/pʊt/　v. 放；安置", "word", "put　")]
    [InlineData("1 Listen and read.", "q-item", "1 ")]
    [InlineData("1a Look at the picture.", "q-item", "1a ")]
    [InlineData("1. mother", "q-item", "1. ")]
    [InlineData("Helen: Hi, Bob!", "dialogue", "Helen: ")]
    [InlineData("Li Ming：I'm fine, thank you.", "dialogue", "Li Ming：")]
    [InlineData("李佳：自転車で 来ました。", "dialogue", "李佳：")]
    [InlineData("Анто́н: Приве́т!", "dialogue", "Анто́н: ")]
    [InlineData("When people meet they shake hands.", "foreign", "")]
    [InlineData("私は毎朝六時に起きます。", "foreign", "")]
    [InlineData("12 June 1912 是一个普通的日子。", "plain", "")]
    [InlineData("10 Hz 的声音人耳听不见。", "plain", "")]
    [InlineData("一天早晨，他说：今天不去了。", "plain", "")]
    [InlineData("电压：U = IR", "entry", "电压：")]
    [InlineData("colour　[ˈkʌlə]　n. 颜色", "word", "colour　")]
    [InlineData("Smith [3] found that people prefer tea.", "foreign", "")]
    [InlineData("The cat [sic] sat on the mat.", "foreign", "")]
    [InlineData("2 NaOH + H2SO4 = Na2SO4 + 2 H2O", "foreign", "")]
    [InlineData("— Привет! Как дела?", "dialogue", "— ")]
    [InlineData("—Samuel Johnson", "foreign", "")]
    [InlineData("-COOH 基团", "foreign", "")]
    [InlineData("Unit 3: At the zoo", "foreign", "")]
    public void ModernParagraphKindsKeepLeadPlusRestEqualToTheSource(string text, string kind, string lead)
    {
        var p = Classify(text);
        Assert.Equal((kind, lead), (p.Kind, p.Lead));
        Assert.Equal(text, p.Lead + p.Rest);
        Assert.Equal(p.Lead.EnumerateRunes().Count(), p.LeadRunes);
    }

    [Fact]
    public void VocabListsSplitIntoWordsWithoutLosingTheGaps()
    {
        const string text = "依傍　穷尽、踌躇（chóuchú）　苍茫。";
        var words = ReaderView.SplitVocabWords(text);
        Assert.NotNull(words);
        Assert.Equal(["依傍", "穷尽", "踌躇（chóuchú）", "苍茫"], words.Select(w => w.Word));
        Assert.Equal(text, string.Concat(words.Select(w => w.Word + w.Gap)));
        Assert.Null(ReaderView.SplitVocabWords("把下面的词语抄写两遍，注意字形。"));
    }

    [Theory]
    [InlineData("これは写真（しゃしん）です", "写真")]
    [InlineData("自転車（じてんしゃ）で来ました", "自転車")]
    [InlineData("昨日食べ物（たべもの）を買う", "食べ物")]
    [InlineData("登楼的人踌躇（chóuchú）良久", "踌躇")]
    [InlineData("费祎（yī）", "祎")]
    [InlineData("一只𬶋（héng）", "𬶋")]
    [InlineData("古都西安（xī'ān）", "西安")]
    [InlineData("老庄稼（zhuāngjia）", "庄稼")]
    [InlineData("战略（lüè）", "略")]
    [InlineData("木（き）", "木")]
    public void ReadingsInBracketsAttachToTheRightCharacters(string text, string expected)
    {
        var span = Assert.Single(RubySyntax.FindSpans(text));
        var runes = text.EnumerateRunes().ToArray();
        Assert.Equal(expected, string.Concat(runes[span.Start..span.Open]));
        Assert.Equal("（", runes[span.Open].ToString());
        Assert.Equal("）", runes[span.End - 1].ToString());
    }

    [Theory]
    [InlineData("助詞（から）")]
    [InlineData("速度（speed）")]
    [InlineData("他来了（笑）。")]
    [InlineData("（しゃしん）")]
    [InlineData("街角的咖啡馆（café）")]
    [InlineData("个人简历（résumé）")]
    [InlineData("局势的缓和（détente）")]
    [InlineData("主格（が）")]
    [InlineData("起点（から）")]
    public void BracketsThatAreNotReadingsAreLeftAlone(string text) => Assert.Empty(RubySyntax.FindSpans(text));

    [Fact]
    public void LongLatinTextInBracketsDoesNotBlowUpTheReadingMatcher()
    {
        var text = "心电图（" + new string('a', 4000) + "，）";
        var clock = Stopwatch.StartNew();
        Assert.Empty(RubySyntax.FindSpans(text));
        Assert.True(clock.ElapsedMilliseconds < 1000, $"用了 {clock.ElapsedMilliseconds} ms");
    }

    [Theory]
    [InlineData("写真を撮る。", "写真を撮る。")]
    [InlineData("这个词读作写真，意思是照片。", "這個詞讀作寫真，意思是照片。")]
    [InlineData("请听录音。駅で会いました。", "請聽錄音。駅で会いました。")]
    [InlineData("只有中文的说明照常转换。", "只有中文的說明照常轉換。")]
    public void OnlyChineseClausesAreConvertedInMixedLines(string hans, string hant)
    {
        var shown = Scripts.Convert(hans, Script.Hant);
        Assert.Equal(hant, shown);
        Assert.Equal(hans.EnumerateRunes().Count(), shown.EnumerateRunes().Count());
    }

    [Fact]
    public void VocabularyRowsAndScriptPolicyProtectJapaneseWithoutKana()
    {
        Block[] blocks = [new Table([["写真", "しゃしん", "照片，这里指相片"], ["长度", "单位", "说明"]]), new Paragraph("写真"), new Paragraph("这里说明用法。")];
        IReadOnlyList<Block> In(ScriptPolicy policy) => ModernBook(policy, blocks).In(Script.Hant, Scripts).Volumes[0].Blocks;

        var auto = In(ScriptPolicy.Auto);
        var rows = ((Table)auto[0]).Rows;
        Assert.Equal(["写真", "しゃしん"], rows[0][..2]);
        Assert.Contains("這裡", rows[0][2].Replace('裏', '裡'));
        Assert.Equal("長度", rows[1][0]);

        var mixed = In(ScriptPolicy.MixedForeign);
        Assert.Equal("写真", ((Paragraph)mixed[1]).Text);
        Assert.NotEqual("这里说明用法。", ((Paragraph)mixed[2]).Text);

        var kept = In(ScriptPolicy.Preserve);
        Assert.Equal("这里说明用法。", ((Paragraph)kept[2]).Text);
        Assert.Equal(auto.Select(b => b.At), kept.Select(b => b.At));
    }

    [Fact]
    public void RegionsMixVerseAndDramaIntoProseWithoutCountingTheMarkers()
    {
        var volume = Read("""
            课文开头。

            ::: 诗
            白日依山尽，
            黄河入海流。
            :::

            ::: 剧本
            〔黄昏。〕

            甲　你看。
            乙　看见了。

            :::

            课文结尾。
            """);
        Assert.Equal(["Paragraph", "Stanza", "DramaCue", "DramaLine", "DramaLine", "Paragraph"], volume.Blocks.Select(b => b.GetType().Name));
        Assert.DoesNotContain(":::", volume.Plain);
        foreach (var b in volume.Blocks)
        {
            var text = TextFormat.PlainText(b);
            Assert.Equal(text, string.Concat(volume.Plain.EnumerateRunes().Skip(b.At).Take(TextFormat.Count(text))));
        }
        Assert.Equal("甲　", TextFormat.SplitSpeaker("甲　你看。"));
        Assert.Null(TextFormat.SplitSpeaker("他说，走吧：现在就走。"));
    }

    [Fact]
    public async Task SungVerseDoesNotTurnItsFirstPhraseIntoASpeaker()
    {
        using var client = factory.CreateClient();
        var html = WebUtility.HtmlDecode(await client.GetStringAsync("/read/textbook-demo/01"));
        Assert.Contains("<strong class=\"drama-speaker\">甲　</strong>", html);
        Assert.Contains("碧云天　黄花地", html);
        Assert.DoesNotContain("<strong class=\"drama-speaker\">碧云天", html);
    }

    [Theory]
    [InlineData("::: 诗\n白日依山尽\n:::", 0)]
    [InlineData("::: 诗\n白日依山尽", 1)]
    [InlineData("白日依山尽\n\n:::", 1)]
    [InlineData("::: 表格\n白日依山尽\n:::", 2)]
    public void CheckWorkVolumeReportsUnbalancedRegions(string body, int expected) =>
        Assert.Equal(expected, TextFormat.CheckWorkVolume("01", "# 第一课\n\n" + body, "第一课", notesInline: false).Issues.Count(i => i.Code == "bad_region"));

    [Fact]
    public void WindowsLineEndingsReadTheSameAsUnixOnes()
    {
        const string md = "# 第一课\n\n一段。\n\n::: 诗\n甲\n乙\n:::\n\n二段。";
        var unix = TextFormat.ReadVolume("01.md", md, notesInline: false);
        var windows = TextFormat.ReadVolume("01.md", md.Replace("\n", "\r\n"), notesInline: false);
        Assert.Equal(unix.Plain, windows.Plain);
        Assert.Equal(unix.Blocks.Select(b => b.At), windows.Blocks.Select(b => b.At));
    }

    [Fact]
    public void ThinkBandHoldsSeveralParagraphsUntilTheNextHeading()
    {
        var volume = Read("### 问题思考\n\n诗里哪两个字最好？\n\n（1）为什么？\n\n补充说明一段。\n\n### 下一节\n\n正文。");
        var blocks = volume.Blocks;
        var band = new TextbookBand(blocks);
        var open = new List<bool>();
        for (var i = 0; i < blocks.Count; i++)
        {
            var rubric = blocks[i] is Heading h ? ReaderView.ClassifyModernRubric(h) : null;
            if (band.EndsBefore(i, rubric is not null, absorbed: false)) band.Close();
            if (rubric is not null) band.Open((Heading)blocks[i], rubric);
            else band.Pass(i, absorbed: false);
            open.Add(band.Kind is not null);
        }
        Assert.Equal([true, true, true, true, false, false], open);
    }

    [Fact]
    public void FootnotesAttachInsideVerseAndDrama()
    {
        var volume = Read("""
            ::: 诗
            白日依山①尽，
            黄河入海流。
            :::

            ① 依山：挨着山。
            """);
        var book = ModernBook(ScriptPolicy.Auto) with { Volumes = [volume] };
        var notes = TextbookFootnotes.Extract(book, volume);
        Assert.Single(notes.Footnotes);
        var stanza = Assert.IsType<Stanza>(volume.Blocks[0]);
        Assert.True(notes.SpansByBlockAt.ContainsKey(stanza.At) || notes.AttachedByAt.ContainsKey(stanza.At));
    }

    /// <summary>页面上每个 data-at 块剥去标签后，都要和原文逐字相同，划线、笔记与进度才不会错位。</summary>
    [Theory]
    [InlineData("zh-Hans")]
    [InlineData("zh-Hant")]
    public async Task EveryRenderedBlockStripsBackToTheSourceText(string lang)
    {
        var library = factory.Services.GetRequiredService<DemoLibrary>();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Accept-Language", lang);
        var seen = new HashSet<string>();
        foreach (var book in library.All(lang))
            foreach (var volume in book.Volumes)
            {
                var html = await client.GetStringAsync($"/read/{book.Id}/{volume.Slug}");
                var shown = RenderedText(html);
                foreach (var block in volume.Blocks.Where(b => b is Paragraph or Verse or Note or Stanza or DramaCue or DramaLine))
                {
                    Assert.True(shown.TryGetValue(block.At, out var text), $"{book.Id}/{volume.Slug} 缺少 data-at={block.At}");
                    Assert.Equal(TextFormat.PlainText(block), text);
                    seen.Add(block.GetType().Name);
                }
            }
        Assert.Superset(new HashSet<string> { "Paragraph", "Verse", "Stanza", "DramaCue", "DramaLine" }, seen);
    }

    [Theory]
    [InlineData("<ruby>")]
    [InlineData("<rp>（</rp><rt>chóuchú</rt><rp>）</rp></ruby>")]
    [InlineData("<span class=\"quote-raw\">&gt; </span>")]
    [InlineData("class=\"vocab-word\"")]
    [InlineData("class=\"step-lead\"")]
    [InlineData("class=\"drama-speaker\"")]
    [InlineData("class=\"stanza-line\"")]
    [InlineData("tb-band tb-example")]
    public async Task TextbookDemoShowsEachTypographicFeature(string marker)
    {
        using var client = factory.CreateClient();
        Assert.Contains(marker, WebUtility.HtmlDecode(await client.GetStringAsync("/read/textbook-demo/01")).Replace("> </span>", "&gt; </span>"));
    }

    [Fact]
    public async Task ForeignParagraphsCarryTheirLanguage()
    {
        using var client = factory.CreateClient();
        var html = await client.GetStringAsync("/read/textbook-demo/02");
        foreach (var lang in new[] { "en", "ja", "ru" }) Assert.Contains($"class=\"dialogue\" lang=\"{lang}\"", html);
        Assert.Contains("<td class=\"compact\"", html);
    }

    private static Dictionary<int, string> RenderedText(string html)
    {
        var found = new Dictionary<int, string>();
        var open = new List<(string Tag, bool Ui, int At, StringBuilder Text)>();
        var at = 0;
        foreach (Match m in Tags().Matches(html))
        {
            if (!open.Exists(o => o.Ui))
                foreach (var o in open) o.Text.Append(WebUtility.HtmlDecode(html[at..m.Index]));
            at = m.Index + m.Length;
            var tag = m.Groups["tag"].Value.ToLowerInvariant();
            if (tag is "" or "br" or "img" or "input" or "link" or "meta" || m.Value.EndsWith("/>", StringComparison.Ordinal)) continue;
            if (m.Groups["end"].Success)
            {
                var i = open.FindLastIndex(o => o.Tag == tag);
                if (i < 0) continue;
                if (open[i].At >= 0) found[open[i].At] = open[i].Text.ToString();
                open.RemoveRange(i, open.Count - i);
                continue;
            }
            var dataAt = DataAt().Match(m.Value);
            open.Add((tag, m.Value.Contains("data-ui", StringComparison.Ordinal), dataAt.Success ? int.Parse(dataAt.Groups[1].Value) : -1, new()));
        }
        return found;
    }

    [GeneratedRegex("""<!--.*?-->|<script\b.*?</script>|<style\b.*?</style>|<!doctype[^>]*>|<(?<end>/)?(?<tag>[a-zA-Z][a-zA-Z0-9]*)(?:[^<>"']|"[^"]*"|'[^']*')*>""", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Tags();

    [GeneratedRegex("data-at=\"(\\d+)\"")]
    private static partial Regex DataAt();
}
