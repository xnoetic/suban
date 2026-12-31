namespace Suban;

/// <summary>
/// 八字命例的静态排盘分析模型（纯查表与规则计算，零外部依赖）。
/// 供 <c>_Case.cshtml</c> 服务端预渲染十神、五行、地支藏干、纳音与原局刑冲合会，
/// 首屏零跳动且在无脚本或开放接口片段下仍保持完整可读。
/// </summary>
public static class CaseChart
{
    public const string Stems = "甲乙丙丁戊己庚辛壬癸";
    public const string Branches = "子丑寅卯辰巳午未申酉戌亥";
    public const string Phases = "木火土金水";

    public static readonly string[] TenGodNames =
        ["比肩", "劫财", "食神", "伤官", "偏财", "正财", "七杀", "正官", "偏印", "正印"];

    public static readonly string[] TenGodShort =
        ["比", "劫", "食", "伤", "才", "财", "杀", "官", "枭", "印"];

    private static readonly int[] BranchPhases = [4, 2, 0, 0, 2, 1, 1, 2, 3, 3, 2, 4];

    // 子平标准地支藏干（本气 → 中气 → 余气）
    private static readonly int[][] BranchHiddenStems =
    [
        [9],          // 子：癸
        [5, 9, 7],    // 丑：己癸辛
        [0, 2, 4],    // 寅：甲丙戊
        [1],          // 卯：乙
        [4, 1, 9],    // 辰：戊乙癸
        [2, 6, 4],    // 巳：丙庚戊
        [3, 5],       // 午：丁己
        [5, 3, 1],    // 未：己丁乙
        [6, 8, 4],    // 申：庚壬戊
        [7],          // 酉：辛
        [4, 7, 3],    // 戌：戊辛丁
        [8, 0],       // 亥：壬甲
    ];

    private static readonly string[] NayinNames =
    [
        "海中金", "炉中火", "大林木", "路旁土", "剑锋金",
        "山头火", "涧下水", "城头土", "白蜡金", "杨柳木",
        "泉中水", "屋上土", "霹雳火", "松柏木", "长流水",
        "沙中金", "山下火", "平地木", "壁上土", "金箔金",
        "覆灯火", "天河水", "大驿土", "钗钏金", "桑柘木",
        "大溪水", "沙中土", "天上火", "石榴木", "大海水",
    ];

    private static readonly string[] StemJoinResult = ["土", "金", "水", "木", "火"];
    private static readonly string[] SeasonLabel = ["寅卯辰会木", "巳午未会火", "申酉戌会金", "亥子丑会水"];
    private static readonly int[][] TrineGroups =
    [
        [8, 0, 4],   // 申子辰水局
        [11, 3, 7],  // 亥卯未木局
        [2, 6, 10],  // 寅午戌火局
        [5, 9, 1],   // 巳酉丑金局
    ];
    private static readonly string[] TrinePhase = ["水", "木", "火", "金"];

    public sealed record HiddenStemInfo(char Stem, int Phase, string GodShort, string GodName);

    public sealed record PillarInfo(
        string Label,
        char Stem,
        char Branch,
        int StemPhase,
        int BranchPhase,
        string StemGod,
        string BranchMainGod,
        IReadOnlyList<HiddenStemInfo> Hidden,
        string Nayin,
        bool IsDay);

    public sealed record LuckInfo(
        string Text,
        char Stem,
        char Branch,
        int StemPhase,
        int BranchPhase,
        string StemGodShort,
        string BranchGodShort,
        string Nayin);

    /// <summary>原局干支间的一条刑冲合会关系。Mask 第 2*p 位为第 p 柱天干，第 2*p+1 位为第 p 柱地支。</summary>
    public sealed record TieInfo(string Kind, string Label, int Mask, string Detail);

    public sealed record Analysis(
        bool IsValid,
        string? MalformedPair,
        IReadOnlyList<PillarInfo> Pillars,
        IReadOnlyList<LuckInfo> Luck,
        IReadOnlyList<TieInfo> Ties,
        string DefaultStatus);

    public static int StemIndex(char c) => Stems.IndexOf(c);
    public static int BranchIndex(char c) => Branches.IndexOf(c);
    public static int StemPhase(int stem) => stem is >= 0 and < 10 ? stem / 2 : -1;
    public static int BranchPhase(int branch) => branch is >= 0 and < 12 ? BranchPhases[branch] : -1;

    /// <summary>从日干 <paramref name="dayStem"/> 看 <paramref name="otherStem"/> 的十神序号（0..9）。</summary>
    public static int TenGodIndex(int dayStem, int otherStem) =>
        ((otherStem / 2 + 5 - dayStem / 2) % 5) * 2 + ((dayStem ^ otherStem) & 1);

    /// <summary>六十甲子序号（0..59）；阴阳不配或越界返回 -1。</summary>
    public static int JiaziOrder(int stem, int branch) =>
        stem is >= 0 and < 10 && branch is >= 0 and < 12 && ((stem ^ branch) & 1) == 0
            ? (stem * 6 - branch * 5 + 60) % 60
            : -1;

    public static string NayinOf(int stem, int branch) =>
        JiaziOrder(stem, branch) is >= 0 and var order ? NayinNames[order / 2] : "";

    public static int[] HiddenStemsOf(int branch) =>
        branch is >= 0 and < 12 ? BranchHiddenStems[branch] : [];

    public static Analysis Analyze(Case model)
    {
        string[] labels = ["年", "月", "日", "时"];
        if (model.Pillars.Count < 4)
            return new(false, "", [], [], [], "");

        Span<int> stems = stackalloc int[4];
        Span<int> branches = stackalloc int[4];
        for (var i = 0; i < 4; i++)
        {
            var p = model.Pillars[i];
            if (p.Length < 2)
                return BuildInvalid(model, labels, p);
            stems[i] = StemIndex(p[0]);
            branches[i] = BranchIndex(p[1]);
            if (stems[i] < 0 || branches[i] < 0)
                return BuildInvalid(model, labels, p);
        }

        var dayStem = stems[2];
        var pillars = new PillarInfo[4];
        for (var i = 0; i < 4; i++)
        {
            var s = stems[i];
            var b = branches[i];
            var hs = BranchHiddenStems[b];
            var hidden = new HiddenStemInfo[hs.Length];
            for (var k = 0; k < hs.Length; k++)
            {
                var g = TenGodIndex(dayStem, hs[k]);
                hidden[k] = new(Stems[hs[k]], StemPhase(hs[k]), TenGodShort[g], TenGodNames[g]);
            }
            var stemGod = i == 2 ? "日主" : TenGodNames[TenGodIndex(dayStem, s)];
            var branchMainGod = TenGodNames[TenGodIndex(dayStem, hs[0])];
            pillars[i] = new(
                labels[i],
                Stems[s],
                Branches[b],
                StemPhase(s),
                BranchPhase(b),
                stemGod,
                branchMainGod,
                hidden,
                NayinOf(s, b),
                i == 2);
        }

        var luck = new List<LuckInfo>(model.Luck.Count);
        foreach (var l in model.Luck)
        {
            if (l.Length >= 2 && StemIndex(l[0]) is >= 0 and var ls && BranchIndex(l[1]) is >= 0 and var lb)
            {
                var sGod = TenGodShort[TenGodIndex(dayStem, ls)];
                var bGod = TenGodShort[TenGodIndex(dayStem, BranchHiddenStems[lb][0])];
                luck.Add(new(l, l[0], l[1], StemPhase(ls), BranchPhase(lb), sGod, bGod, NayinOf(ls, lb)));
            }
            else if (l.Length >= 2)
            {
                luck.Add(new(l, l[0], l[1], -1, -1, "", "", ""));
            }
        }

        var ties = ComputeTies(stems, branches);
        var dayChar = Stems[dayStem];
        var dayPhase = Phases[StemPhase(dayStem)];
        var dayNayin = pillars[2].Nayin;
        var summary = BuildDefaultStatus(dayChar, dayPhase, dayNayin, pillars, ties);
        return new(true, null, pillars, luck, ties, summary);
    }

    private static Analysis BuildInvalid(Case model, string[] labels, string badPair)
    {
        var pillars = new List<PillarInfo>(4);
        for (var i = 0; i < Math.Min(4, model.Pillars.Count); i++)
        {
            var p = model.Pillars[i];
            var sc = p.Length > 0 ? p[0] : ' ';
            var bc = p.Length > 1 ? p[1] : ' ';
            pillars.Add(new(labels[i], sc, bc, -1, -1, "", "", [], "", i == 2));
        }
        var luck = model.Luck.Where(l => l.Length >= 2)
            .Select(l => new LuckInfo(l, l[0], l[1], -1, -1, "", "", ""))
            .ToList();
        return new(false, badPair, pillars, luck, [], $"底本这里印作「{badPair}」，不成干支，所以不排关系。");
    }

    private static string BuildDefaultStatus(
        char dayChar, char dayPhase, string dayNayin, PillarInfo[] pillars, IReadOnlyList<TieInfo> ties)
    {
        var dayDesc = string.IsNullOrEmpty(dayNayin)
            ? $"日主{dayChar}（{dayPhase}），生于{pillars[1].Branch}月"
            : $"日主{dayChar}（{dayPhase}，日柱纳音{dayNayin}），生于{pillars[1].Branch}月";
        if (ties.Count == 0)
            return $"{dayDesc}。点任一干支或大运查看生克与刑冲合会。";
        var tieNames = string.Join('、', ties.Select(t => t.Label));
        return $"{dayDesc}。原局见{tieNames}。";
    }

    private static List<TieInfo> ComputeTies(ReadOnlySpan<int> stems, ReadOnlySpan<int> branches)
    {
        var found = new List<TieInfo>(8);
        var n = stems.Length;

        void Merge(string kind, string label, int mask, string detail)
        {
            for (var i = 0; i < found.Count; i++)
            {
                if (found[i].Label == label)
                {
                    found[i] = found[i] with { Mask = found[i].Mask | mask };
                    return;
                }
            }
            found.Add(new(kind, label, mask, detail));
        }

        // 1. 天干五合
        for (var i = 0; i < n; i++)
        {
            for (var j = i + 1; j < n; j++)
            {
                if (Math.Abs(stems[i] - stems[j]) == 5)
                {
                    var lo = Math.Min(stems[i], stems[j]);
                    var hi = Math.Max(stems[i], stems[j]);
                    var label = $"{Stems[lo]}{Stems[hi]}合{StemJoinResult[lo]}";
                    Merge("join", label, (1 << (i * 2)) | (1 << (j * 2)), $"{Stems[lo]}{Stems[hi]}天干五合，化气属{StemJoinResult[lo]}。");
                }
            }
        }

        // 2. 地支三会方
        for (var q = 0; q < 4; q++)
        {
            int mask = 0, seen = 0;
            for (var i = 0; i < n; i++)
            {
                if ((branches[i] + 10) % 12 / 3 == q)
                {
                    mask |= 1 << (i * 2 + 1);
                    seen |= 1 << branches[i];
                }
            }
            if (int.PopCount(seen) == 3)
                Merge("join", SeasonLabel[q], mask, $"{SeasonLabel[q]}，一方专旺之气。");
        }

        // 3. 地支三合局 / 半合
        for (var g = 0; g < 4; g++)
        {
            var grp = TrineGroups[g];
            int mask = 0, seen = 0;
            var hasCenter = false;
            for (var i = 0; i < n; i++)
            {
                var b = branches[i];
                if (b == grp[0] || b == grp[1] || b == grp[2])
                {
                    mask |= 1 << (i * 2 + 1);
                    seen |= 1 << b;
                    if (b == grp[1]) hasCenter = true;
                }
            }
            var cnt = int.PopCount(seen);
            if (cnt == 3)
            {
                var label = $"{Branches[grp[0]]}{Branches[grp[1]]}{Branches[grp[2]]}合{TrinePhase[g]}";
                Merge("join", label, mask, $"{label}，长生、帝旺、墓库三合聚气。");
            }
            else if (cnt == 2 && hasCenter)
            {
                var first = (seen & (1 << grp[0])) != 0 ? grp[0] : grp[1];
                var second = (seen & (1 << grp[0])) != 0 ? grp[1] : grp[2];
                var label = $"{Branches[first]}{Branches[second]}半合";
                Merge("join", label, mask, $"{Branches[first]}{Branches[second]}半合{TrinePhase[g]}局。");
            }
        }

        // 4. 地支六合
        for (var i = 0; i < n; i++)
        {
            for (var j = i + 1; j < n; j++)
            {
                if ((branches[i] + branches[j]) % 12 == 1)
                {
                    var lo = Math.Min(branches[i], branches[j]);
                    var hi = Math.Max(branches[i], branches[j]);
                    var label = $"{Branches[lo]}{Branches[hi]}合";
                    Merge("join", label, (1 << (i * 2 + 1)) | (1 << (j * 2 + 1)), $"{Branches[lo]}{Branches[hi]}地支六合。");
                }
            }
        }

        // 5. 地支六冲
        for (var i = 0; i < n; i++)
        {
            for (var j = i + 1; j < n; j++)
            {
                if (Math.Abs(branches[i] - branches[j]) == 6)
                {
                    var lo = Math.Min(branches[i], branches[j]);
                    var hi = Math.Max(branches[i], branches[j]);
                    var label = $"{Branches[lo]}{Branches[hi]}冲";
                    Merge("clash", label, (1 << (i * 2 + 1)) | (1 << (j * 2 + 1)), $"{Branches[lo]}{Branches[hi]}地支六冲，方位对冲。");
                }
            }
        }

        // 6. 地支相刑（含三刑合并与自刑）
        var punishPairs = new List<(int A, int B, int Mask)>();
        for (var i = 0; i < n; i++)
        {
            for (var j = i + 1; j < n; j++)
            {
                int a = Math.Min(branches[i], branches[j]), b = Math.Max(branches[i], branches[j]);
                if (BranchesPunish(a, b))
                    punishPairs.Add((a, b, (1 << (i * 2 + 1)) | (1 << (j * 2 + 1))));
            }
        }
        foreach (var (a, b, mask) in punishPairs)
        {
            if (a == b)
                Merge("punish", $"{Branches[a]}{Branches[a]}自刑", mask, $"{Branches[a]}{Branches[a]}地支自刑。");
            else
                Merge("punish", $"{Branches[a]}{Branches[b]}刑", mask, $"{Branches[a]}{Branches[b]}地支相刑。");
        }
        foreach (var three in (string[])["寅巳申", "丑未戌"])
        {
            int pairCount = 0, unionMask = 0;
            for (var i = 0; i < found.Count; i++)
            {
                var lb = found[i].Label;
                if (lb.Length == 3 && lb[2] == '刑' && three.Contains(lb[0]) && three.Contains(lb[1]))
                {
                    pairCount++;
                    unionMask |= found[i].Mask;
                }
            }
            if (pairCount < 3) continue;
            found.RemoveAll(t => t.Label.Length == 3 && t.Label[2] == '刑' && three.Contains(t.Label[0]) && three.Contains(t.Label[1]));
            found.Add(new("punish", three + "三刑", unionMask, $"{three}三刑俱全。"));
        }

        // 7. 地支六害
        for (var i = 0; i < n; i++)
        {
            for (var j = i + 1; j < n; j++)
            {
                if ((branches[i] + branches[j]) % 12 == 7)
                {
                    var lo = Math.Min(branches[i], branches[j]);
                    var hi = Math.Max(branches[i], branches[j]);
                    var label = $"{Branches[lo]}{Branches[hi]}害";
                    Merge("harm", label, (1 << (i * 2 + 1)) | (1 << (j * 2 + 1)), $"{Branches[lo]}{Branches[hi]}地支六害。");
                }
            }
        }

        return found;
    }

    public static bool BranchesPunish(int a, int b)
    {
        if (a > b) (a, b) = (b, a);
        return (a, b) switch
        {
            (0, 3) or (2, 5) or (5, 8) or (2, 8) or (1, 10) or (7, 10) or (1, 7) => true,
            _ => a == b && a is 4 or 6 or 9 or 11,
        };
    }
}
