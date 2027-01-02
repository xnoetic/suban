using Suban;
using Xunit;

namespace Suban.Tests;

public sealed class TextFormatAndProfilesTests
{
    [Fact]
    public void PoetryStanza_PreservesLinesAndStrictRuneOffsets()
    {
        var md = """
# 蝶恋花·春景

花褪残红青杏小。
燕子飞时，绿水人家绕。

墙里秋千墙外道。
多情却被无情恼。
""";
        var vol = TextFormat.ReadLiteraryVolume("dielianhua", "蝶恋花·春景", md, ReadingProfile.Poetry);
        var stanzas = vol.Blocks.OfType<Stanza>().ToList();
        Assert.Equal(2, stanzas.Count);
        Assert.Equal(2, stanzas[0].Lines.Count);
        Assert.Equal(0, stanzas[0].At);
        var expectedSecondAt = TextFormat.Count(TextFormat.PlainText(stanzas[0])) + 1;
        Assert.Equal(expectedSecondAt, stanzas[1].At);
        Assert.Contains("花褪残红青杏小。\n燕子飞时，绿水人家绕。", vol.Plain);
    }

    [Fact]
    public void PoetryAriaHeader_SplitsLabelIntoStanzaWithoutLosingOffset()
    {
        var md = """
# 天净沙

【越调·天净沙】
枯藤老树昏鸦，
小桥流水人家。
""";
        var vol = TextFormat.ReadLiteraryVolume("tianjingsha", "天净沙", md, ReadingProfile.Poetry);
        var st = Assert.Single(vol.Blocks.OfType<Stanza>());
        Assert.Equal("【越调·天净沙】", st.Label);
        Assert.Equal(2, st.Lines.Count);
        Assert.Equal(0, st.At);
        Assert.Equal("【越调·天净沙】\n枯藤老树昏鸦，\n小桥流水人家。", TextFormat.PlainText(st));
    }

    [Fact]
    public void DramaProfile_SeparatesStageCuesAriaAndDialogueWithExactOffsets()
    {
        var md = """
# 窦娥冤 第一折

〔正旦做悲科，唱〕

**【仙吕·赏花时】** 我也只为无计营生四壁贫。

〔下〕
""";
        var vol = TextFormat.ReadLiteraryVolume("act-1", "第一折", md, ReadingProfile.Drama);
        Assert.Equal(3, vol.Blocks.Count);
        var cue1 = Assert.IsType<DramaCue>(vol.Blocks[0]);
        var line = Assert.IsType<DramaLine>(vol.Blocks[1]);
        var cue2 = Assert.IsType<DramaCue>(vol.Blocks[2]);

        Assert.Equal("〔正旦做悲科，唱〕", cue1.Text);
        Assert.Equal("【仙吕·赏花时】", line.Aria);
        Assert.Equal("我也只为无计营生四壁贫。", line.Text);
        Assert.True(line.IsVerse);
        Assert.Equal(0, cue1.At);
        Assert.Equal(TextFormat.Count(cue1.Text) + 1, line.At);
        Assert.Equal(line.At + TextFormat.Count(TextFormat.PlainText(line)) + 1, cue2.At);
    }

    [Fact]
    public void IllustrationAndCustomBlock_DoNotShiftSubsequentRuneOffsets()
    {
        var p1 = new Paragraph("第一段正文。");
        var ill = new Illustration("/media/plate1.webp", "古本插图", "明刻本绣像");
        var ext = new DemoNoteBlock("扩展", "内容");
        var p2 = new Paragraph("第二段正文。");

        var placed = TextFormat.Place([p1, ill, ext, p2]).ToList();
        Assert.Equal(0, placed[0].At);
        Assert.Equal(-1, placed[1].At);
        Assert.Equal(-1, placed[2].At);
        Assert.Equal(TextFormat.Count(p1.Text) + 1, placed[3].At);
    }

    [Fact]
    public void ReadingProfileAuto_MatchesDengxiaConventions()
    {
        var cover = Covers.ForWork("test", "测试", "xuan");
        var classical = new Book("a", "诸子", "庄子", "庄周", "梦", "", "") { Era = "战国", Cover = cover };
        var novel = new Book("b", "小说", "红楼梦", "曹雪芹", "梦", "", "") { Era = "清", Cover = cover };
        var modern = new Book("c", "物理", "物理", "编", "力", "", "") { Era = "现代", Cover = cover };
        var western18 = new Book("w18", "经济", "论人口", "作者", "population", "", "") { Era = "18世纪", Cover = cover };
        var western19 = new Book("w19", "经济", "论法则", "作者", "la loi", "", "") { Era = "19世纪", Cover = cover };
        var explicitPoetry = new Book("d", "文学", "诗选", "苏轼", "月", "", "") { Era = "宋", Profile = ReadingProfile.Poetry, Cover = cover };

        Assert.Equal(ReadingProfile.Classical, classical.EffectiveProfile);
        Assert.Equal(ReadingProfile.Novel, novel.EffectiveProfile);
        Assert.Equal(ReadingProfile.ModernProse, modern.EffectiveProfile);
        Assert.Equal(ReadingProfile.ModernProse, western18.EffectiveProfile);
        Assert.Equal(ReadingProfile.ModernProse, western19.EffectiveProfile);
        Assert.True(western18.UsesTextbookFootnotes);
        Assert.Equal(ReadingProfile.Poetry, explicitPoetry.EffectiveProfile);

        Assert.Contains("17世纪", Library.Eras);
        Assert.Contains("18世纪", Library.Eras);
        Assert.Contains("19世纪", Library.Eras);
        Assert.Contains("20世纪", Library.Eras);
        Assert.True(Array.IndexOf(Library.Eras, "清") < Array.IndexOf(Library.Eras, "18世纪"));
        Assert.True(Array.IndexOf(Library.Eras, "18世纪") < Array.IndexOf(Library.Eras, "19世纪"));
        Assert.True(Array.IndexOf(Library.Eras, "19世纪") < Array.IndexOf(Library.Eras, "民国"));
        Assert.True(Array.IndexOf(Library.Eras, "民国") < Array.IndexOf(Library.Eras, "20世纪"));
        Assert.Equal("近代", Library.Period("17世纪"));
        Assert.Equal("近代", Library.Period("18世纪"));
        Assert.Equal("近代", Library.Period("19世纪"));
        Assert.Equal("20世纪", Library.Period("20世纪"));
    }

    [Fact]
    public void TableWithBlankDataRows_PreservesRowsColumnsAndZeroRuneOffsets()
    {
        var md = """
# 实验记录 卷一

| 编号 | 现象 | 结论 |
| --- | :---: | ---: |
| 1 | 产生气泡 | 有气体生成 |
| | | |
|  |  |  |

实验结束后整理仪器。
""";
        var vol = TextFormat.ReadVolume("01.md", md, notesInline: false);
        var table = Assert.Single(vol.Blocks.OfType<Table>());
        var after = Assert.Single(vol.Blocks.OfType<Paragraph>());

        Assert.Equal(4, table.Rows.Count);
        Assert.All(table.Rows, row => Assert.Equal(3, row.Length));
        Assert.Equal(["", "", ""], table.Rows[2]);
        Assert.Equal(["", "", ""], table.Rows[3]);
        Assert.Equal(0, table.At);
        Assert.Equal(TextFormat.Count(TextFormat.PlainText(table)) + 1, after.At);
        Assert.Equal("编号|现象|结论\n1|产生气泡|有气体生成\n||\n||", TextFormat.PlainText(table));

        var (issues, checkedVol) = TextFormat.CheckWorkVolume("01", md, "实验记录", notesInline: false);
        Assert.Empty(issues);
        Assert.NotNull(checkedVol);
        Assert.Equal(vol.Plain, checkedVol.Plain);
    }

    [Fact]
    public void TableWithoutDelimiterRow_DoesNotMistakeBlankDataRowForRule()
    {
        var md = """
# 实验记录 卷一

| 编号 | 现象 |
| | |
""";
        var (issues, _) = TextFormat.CheckWorkVolume("01", md, "实验记录", notesInline: false);
        Assert.Contains(issues, i => i.Code == "bad_table" && i.Message.Contains("分隔行"));
    }

    [Fact]
    public void SingleColumnTableRule_StillFiltersDelimiterAndPreservesBlankRow()
    {
        var md = """
# 单列表 卷一

| 项目 |
|---|
| |
""";
        var vol = TextFormat.ReadVolume("01.md", md, notesInline: false);
        var table = Assert.Single(vol.Blocks.OfType<Table>());
        Assert.Equal(2, table.Rows.Count);
        Assert.Equal(["项目"], table.Rows[0]);
        Assert.Equal([""], table.Rows[1]);
    }

    [Fact]
    public void DashesFilledInADataRowAreNotADelimiterRow()
    {
        var md = """
# 实验记录 卷一

| 编号 | 现象 |
| --- | --- |
| 1 | 无 |
| - | - |
""";
        var table = Assert.Single(TextFormat.ReadVolume("01.md", md, notesInline: false).Blocks.OfType<Table>());
        Assert.Equal(3, table.Rows.Count);
        Assert.Equal(["-", "-"], table.Rows[2]);

        var (issues, _) = TextFormat.CheckWorkVolume("01", md, "实验记录", notesInline: false);
        Assert.Empty(issues);
    }
}
