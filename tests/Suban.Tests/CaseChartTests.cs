using Suban;
using Xunit;

namespace Suban.Tests;

public sealed class CaseChartTests
{
    [Fact]
    public void TenGods_MatchAll100StemPairs()
    {
        // 甲日主对十天干依次为：比肩、劫财、食神、伤官、偏财、正财、七杀、正官、偏印、正印
        for (var o = 0; o < 10; o++)
            Assert.Equal(o, CaseChart.TenGodIndex(0, o));

        // 乙日主（阴木）对甲（阳木）为劫财(1)，对庚（阳金）为正官(7)，对辛（阴金）为七杀(6)
        Assert.Equal(1, CaseChart.TenGodIndex(1, 0));
        Assert.Equal(0, CaseChart.TenGodIndex(1, 1));
        Assert.Equal(7, CaseChart.TenGodIndex(1, 6));
        Assert.Equal(6, CaseChart.TenGodIndex(1, 7));

        // 庚日主（阳金）对丙（阳火）为七杀(6)，对丁（阴火）为正官(7)，对戊（阳土）为偏印(8)
        Assert.Equal(6, CaseChart.TenGodIndex(6, 2));
        Assert.Equal(7, CaseChart.TenGodIndex(6, 3));
        Assert.Equal(8, CaseChart.TenGodIndex(6, 4));
    }

    [Fact]
    public void Nayin_MatchesSixtyJiaziCycle()
    {
        Assert.Equal("海中金", CaseChart.NayinOf(0, 0)); // 甲子
        Assert.Equal("海中金", CaseChart.NayinOf(1, 1)); // 乙丑
        Assert.Equal("松柏木", CaseChart.NayinOf(7, 3)); // 辛卯
        Assert.Equal("山下火", CaseChart.NayinOf(3, 9)); // 丁酉
        Assert.Equal("路旁土", CaseChart.NayinOf(6, 6)); // 庚午
        Assert.Equal("涧下水", CaseChart.NayinOf(2, 0)); // 丙子
        Assert.Equal("大海水", CaseChart.NayinOf(9, 11)); // 癸亥
        Assert.Equal("", CaseChart.NayinOf(0, 1)); // 甲丑阴阳不配
    }

    [Fact]
    public void Analyze_ComputesHiddenStemsAndTiesAccurately()
    {
        var c = new Case(["辛卯", "丁酉", "庚午", "丙子"], ["丙申", "乙未"]);
        var a = CaseChart.Analyze(c);
        Assert.True(a.IsValid);
        Assert.Equal(4, a.Pillars.Count);
        Assert.Equal("日主", a.Pillars[2].StemGod);
        Assert.Equal("劫财", a.Pillars[0].StemGod);
        Assert.Equal("正官", a.Pillars[1].StemGod);
        Assert.Equal("七杀", a.Pillars[3].StemGod);
        Assert.Equal("松柏木", a.Pillars[0].Nayin);
        Assert.Equal("路旁土", a.Pillars[2].Nayin);

        // 丙辛合水、卯酉冲、子午冲
        Assert.Contains(a.Ties, t => t.Label == "丙辛合水" && t.Kind == "join");
        Assert.Contains(a.Ties, t => t.Label == "卯酉冲" && t.Kind == "clash");
        Assert.Contains(a.Ties, t => t.Label == "子午冲" && t.Kind == "clash");

        // 午藏丁己
        Assert.Equal(['丁', '己'], a.Pillars[2].Hidden.Select(h => h.Stem).ToArray());

        // 大运十神简标与原书大运保留
        Assert.Equal(2, a.Luck.Count);
        Assert.Equal("杀", a.Luck[0].StemGodShort);
        Assert.Equal("比", a.Luck[0].BranchGodShort);
        Assert.Single(a.Tracks);
        Assert.False(a.Tracks[0].Computed);

        // 全部有效命例均自动推算 8 组十年流年（1–80 岁），第 1 岁与第 61 岁同为年柱辛卯
        Assert.Equal(8, a.Decades.Count);
        Assert.Equal("1–10岁", a.Decades[0].Label);
        Assert.Equal("辛卯", a.Decades[0].Years[0].Text);
        Assert.Equal("壬辰", a.Decades[0].Years[1].Text);
        Assert.Equal("辛卯", a.Decades[6].Years[0].Text);
        Assert.Equal(61, a.Decades[6].Years[0].Age);
    }

    [Fact]
    public void ComputeMonthlyAndDailyXun_FollowFiveTigersAndSixtyJiazi()
    {
        // 五虎遁：丙年(2) 正月庚寅、腊月辛丑；甲年(0) 正月丙寅、腊月丁丑
        var bingMonths = CaseChart.ComputeMonthly(2, 6);
        Assert.Equal(12, bingMonths.Count);
        Assert.Equal(("正月", "庚寅"), (bingMonths[0].Label, bingMonths[0].Text));
        Assert.Equal(("二月", "辛卯"), (bingMonths[1].Label, bingMonths[1].Text));
        Assert.Equal(("腊月", "辛丑"), (bingMonths[11].Label, bingMonths[11].Text));

        var jiaMonths = CaseChart.ComputeMonthly(0, 6);
        Assert.Equal(("正月", "丙寅"), (jiaMonths[0].Label, jiaMonths[0].Text));
        Assert.Equal(("腊月", "丁丑"), (jiaMonths[11].Label, jiaMonths[11].Text));
        Assert.Empty(CaseChart.ComputeMonthly(10, 0));

        // 六旬六十甲子：6 旬 × 10 日覆盖甲子(0)至癸亥(59)
        var allDays = Enumerable.Range(0, CaseChart.DefaultDailyXuns)
            .Select(x => CaseChart.ComputeDailyXun(6, x)!)
            .ToArray();
        Assert.Equal(["甲子旬", "甲戌旬", "甲申旬", "甲午旬", "甲辰旬", "甲寅旬"], allDays.Select(x => x.Label).ToArray());
        var flat = allDays.SelectMany(x => x.Days).ToArray();
        Assert.Equal(60, flat.Length);
        Assert.Equal("甲子", flat[0].Text);
        Assert.Equal("癸酉", flat[9].Text);
        Assert.Equal("甲戌", flat[10].Text);
        Assert.Equal("癸亥", flat[59].Text);
        Assert.Equal(60, flat.Select(d => d.Text).Distinct().Count());
        Assert.Null(CaseChart.ComputeDailyXun(6, 6));
    }

    [Fact]
    public void Analyze_AutoComputesDualGenderLuckWhenGenderUnspecified()
    {
        // 《三命通会》时上正官：辛未 辛卯 庚戌 壬午（阴年辛，月柱辛卯）
        var unknown = CaseChart.Analyze(new Case(["辛未", "辛卯", "庚戌", "壬午"], []));
        Assert.True(unknown.IsValid);
        Assert.Equal(2, unknown.Tracks.Count);
        Assert.True(unknown.Tracks[0].Computed);
        Assert.Equal(CaseGender.Male, unknown.Tracks[0].Gender);
        Assert.Equal("逆行", unknown.Tracks[0].Direction);
        Assert.Equal(
            ["庚寅", "己丑", "戊子", "丁亥", "丙戌", "乙酉", "甲申", "癸未"],
            unknown.Tracks[0].Steps.Select(s => s.Text).ToArray());

        Assert.True(unknown.Tracks[1].Computed);
        Assert.Equal(CaseGender.Female, unknown.Tracks[1].Gender);
        Assert.Equal("顺行", unknown.Tracks[1].Direction);
        Assert.Equal(
            ["壬辰", "癸巳", "甲午", "乙未", "丙申", "丁酉", "戊戌", "己亥"],
            unknown.Tracks[1].Steps.Select(s => s.Text).ToArray());

        // 明确男命只排男命大运；明确女命只排女命大运
        var male = CaseChart.Analyze(new Case(["甲子", "丙寅", "戊辰", "庚申"], []) { Gender = CaseGender.Male });
        Assert.Single(male.Tracks);
        Assert.Equal("顺行", male.Tracks[0].Direction);
        Assert.Equal(["丁卯", "戊辰", "己巳"], male.Tracks[0].Steps.Take(3).Select(s => s.Text).ToArray());

        var female = CaseChart.Analyze(new Case(["甲子", "丙寅", "戊辰", "庚申"], []) { Gender = CaseGender.Female });
        Assert.Single(female.Tracks);
        Assert.Equal("逆行", female.Tracks[0].Direction);
        Assert.Equal(["乙丑", "甲子", "癸亥"], female.Tracks[0].Steps.Take(3).Select(s => s.Text).ToArray());
    }

    [Fact]
    public void Analyze_MergesThreePunishmentsAndThreeMeetings()
    {
        var punish = CaseChart.Analyze(new Case(["甲寅", "丙巳", "戊申", "庚申"], []));
        Assert.Contains(punish.Ties, t => t.Label == "寅巳申三刑" && t.Kind == "punish");
        Assert.DoesNotContain(punish.Ties, t => t.Label == "寅巳刑");

        var season = CaseChart.Analyze(new Case(["甲寅", "丁卯", "戊辰", "癸亥"], []));
        Assert.Contains(season.Ties, t => t.Label == "寅卯辰会木" && t.Kind == "join");

        var trine = CaseChart.Analyze(new Case(["壬申", "壬子", "戊辰", "甲寅"], []));
        Assert.Contains(trine.Ties, t => t.Label == "申子辰合水" && t.Kind == "join");
    }

    [Fact]
    public void Analyze_HandlesMalformedBaseTextGracefully()
    {
        var bad = CaseChart.Analyze(new Case(["甲子", "丙某", "戊辰", "庚申"], ["丁卯"]));
        Assert.False(bad.IsValid);
        Assert.Equal("丙某", bad.MalformedPair);
        Assert.Contains("不成干支", bad.DefaultStatus);
    }

    [Fact]
    public void TextFormat_ParsesFourPillarOnlyCaseWithZeroRuneDrift()
    {
        const string md = "# 命例测试 卷一\n\n庚申　庚辰　戊辰　戊午\n\n此造清气在庚金。\n";
        var vol = TextFormat.ReadVolume("01.md", md, notesInline: false);
        var c = Assert.IsType<Case>(vol.Blocks[0]);
        Assert.Equal(["庚申", "庚辰", "戊辰", "戊午"], c.Pillars);
        Assert.Empty(c.Luck);
        Assert.Equal("庚申　庚辰　戊辰　戊午", TextFormat.PlainText(c));
        Assert.Equal(0, c.At);
        Assert.Equal(TextFormat.Count("庚申　庚辰　戊辰　戊午") + 1, vol.Blocks[1].At);

        // 顺次连数六十甲子不当作命例
        const string seq = "# 序列表 卷一\n\n甲子　乙丑　丙寅　丁卯\n";
        var volSeq = TextFormat.ReadVolume("01.md", seq, notesInline: false);
        Assert.IsType<Paragraph>(volSeq.Blocks[0]);
    }

    [Fact]
    public void TextFormat_RecognizesLuoluziThreeCommentatorsWithZeroRuneDrift()
    {
        const string md = """
# 珞琭子赋注 卷上

> 元一氣兮先天

王廷光曰太虚寥廓一氣往來

李仝曰一氣未分混沌之始

曇瑩曰此言先天造化之源
""";
        var vol = TextFormat.ReadVolume("01.md", md, notesInline: false);
        Assert.Equal(4, vol.Blocks.Count);
        var n1 = Assert.IsType<Note>(vol.Blocks[1]);
        var n2 = Assert.IsType<Note>(vol.Blocks[2]);
        var n3 = Assert.IsType<Note>(vol.Blocks[3]);

        Assert.Equal("wangtingguang", n1.AuthorKey);
        Assert.Equal("litong", n2.AuthorKey);
        Assert.Equal("tanying", n3.AuthorKey);
        Assert.Equal("王廷光曰太虚寥廓一氣往來", TextFormat.PlainText(n1));
        Assert.Equal("李仝曰一氣未分混沌之始", TextFormat.PlainText(n2));
        Assert.Equal("曇瑩曰此言先天造化之源", TextFormat.PlainText(n3));
        Assert.Equal("dai", Annotations.ToneOf(n1.AuthorKey));
        Assert.Equal("qing", Annotations.ToneOf(n2.AuthorKey));
        Assert.Equal("zi", Annotations.ToneOf(n3.AuthorKey));
    }
}
