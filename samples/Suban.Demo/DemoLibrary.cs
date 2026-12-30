using Suban;

public sealed class DemoLibrary
{
    public ScriptTables Scripts { get; }
    public IReadOnlyDictionary<string, Book> Hans { get; }
    public IReadOnlyDictionary<string, Book> Hant { get; }

    public DemoLibrary()
    {
        var glyphDir = Path.Combine(AppContext.BaseDirectory, "glyphs");
        Scripts = Directory.Exists(glyphDir) ? ScriptTables.FromDirectory(glyphDir) : ScriptTables.Empty;

        var raw = new List<Book>
        {
            BuildClassical(),
            BuildNovel(),
            BuildModern(),
            BuildPoetry(),
            BuildDrama(),
            BuildMultilingual(),
        };

        Hans = raw.ToDictionary(b => b.Id, b => b.In(Script.Hans, Scripts), StringComparer.Ordinal);
        Hant = raw.ToDictionary(b => b.Id, b => b.In(Script.Hant, Scripts), StringComparer.Ordinal);
    }

    public Book? Find(string id, string lang) =>
        (lang == Script.Hant ? Hant : Hans).GetValueOrDefault(id);

    public IReadOnlyList<Book> All(string lang) =>
        [.. (lang == Script.Hant ? Hant : Hans).Values];

    private static Book BuildClassical()
    {
        var md = """
# 庄子 齐物论

## 梦蝶

昔者庄周梦为胡蝶，栩栩然胡蝶也（自喻适志与！不知周也）。俄然觉，则蘧蘧然周也。

原注：此明物化之理，梦觉两忘。

不知周之梦为胡蝶与，胡蝶之梦为周与？周与胡蝶，则必有分矣。此之谓物化。
""";
        var vol = TextFormat.ReadVolume("02.md", md, notesInline: false);
        var blocks = vol.Blocks.ToList();
        blocks.Insert(2, new Gloss(["从前庄周梦见自己变成蝴蝶，欣然自得地飞舞着，完全忘了自己原本是庄周。"], "素版示例白话", "示例"));
        blocks.Add(new DemoNoteBlock("宿主扩展块示意", "宿主站点可通过 CustomBlock + IBlockExtensionRenderer 挂载专属互动组件而不侵入素版内核。"));
        return new Book("zhuangzi", "诸子", "庄子", "战国 庄周", "昔者庄周梦为胡蝶", "先秦道家经典示例。", "公有领域底本")
        {
            Era = "战国",
            Original = Script.Hans,
            Profile = ReadingProfile.Classical,
            Cover = Covers.ForWork("zhuangzi", "庄子", "song"),
            Volumes = [vol with { Blocks = blocks }],
        };
    }

    private static Book BuildNovel()
    {
        var md = """
# 红楼梦 第二十三回　西厢记妙词通戏语　牡丹亭艳曲警芳心

黛玉自那日见了宝玉之后，心下正自恍惚，行至梨香院墙角上，只听墙内笛韵悠扬，歌声婉转。

> 原来姹紫嫣红开遍，似这般都付与断井颓垣。良辰美景奈何天，赏心乐事谁家院！

听了这两句，不觉心动神摇。欲知后事如何，且听下回分解。
""";
        var vol = TextFormat.ReadVolume("023.md", md, notesInline: false);
        return new Book("hongloumeng", "小说", "红楼梦", "清 曹雪芹", "姹紫嫣红开遍", "章回小说回目、嵌诗与回末收束示例。", "公有领域底本")
        {
            Era = "清",
            Original = Script.Hans,
            Profile = ReadingProfile.Novel,
            Cover = Covers.ForWork("hongloumeng", "红楼梦", "zhe"),
            Volumes = [vol],
        };
    }

    private static Book BuildModern()
    {
        var md = """
# 示例教材 2·1　能量与变化

## 2·1·1 守恒关系

在封闭系统中，总能量保持不变，满足 $E = mc^2$ 与 $\Delta U = Q + W$。

### 材料研读

史料所载制度变迁，皆有其社会经济根源。

——《示例史料选编》

### 问题思考

（1）说明上述公式中各物理量的单位。
""";
        var vol = TextFormat.ReadVolume("01.md", md, notesInline: false);
        return new Book("modern-demo", "现代", "现代著作示例", "素版编", "总能量保持不变", "多级编号、栏目带、史料出处与 KaTeX 公式示例。", "示例文本")
        {
            Era = "现代",
            Original = Script.Hans,
            Profile = ReadingProfile.ModernProse,
            Cover = Covers.ForWork("modern-demo", "现代著作示例", "dai"),
            Volumes = [vol],
        };
    }

    private static Book BuildPoetry()
    {
        var md = """
# 蝶恋花·春景

花褪残红青杏小。
燕子飞时，绿水人家绕。
枝上柳绵吹又少。
天涯何处无芳草。

墙里秋千墙外道。
墙外行人，墙里佳人笑。
笑渐不闻声渐悄。
多情却被无情恼。
""";
        var vol = TextFormat.ReadLiteraryVolume("dielianhua", "蝶恋花·春景", md, ReadingProfile.Poetry);
        return new Book("sushi-ci", "诗词", "东坡乐府选", "宋 苏轼", "天涯何处无芳草", "双调词上下阕排版示例。", "公有领域底本")
        {
            Era = "宋",
            Original = Script.Hans,
            Profile = ReadingProfile.Poetry,
            Cover = Covers.ForWork("sushi-ci", "东坡乐府选", "xuan"),
            Volumes = [vol],
        };
    }

    private static Book BuildDrama()
    {
        var md = """
# 窦娥冤 第一折

〔正旦做悲科，唱〕

**【仙吕·赏花时】** 我也只为无计营生四壁贫，因此上割舍得亲儿在两处分。从今日远践洛阳尘，又不知归期定准，则落的无语暗消魂。

〔下〕
""";
        var vol = TextFormat.ReadLiteraryVolume("act-1", "第一折", md, ReadingProfile.Drama);
        return new Book("doueyuan", "戏曲", "感天动地窦娥冤", "元 关汉卿", "无语暗消魂", "元杂剧科介与曲牌唱词示例。", "公有领域底本")
        {
            Era = "元",
            Original = Script.Hans,
            Profile = ReadingProfile.Drama,
            Cover = Covers.ForWork("doueyuan", "窦娥冤", "zhe"),
            Volumes = [vol],
        };
    }

    private static Book BuildMultilingual()
    {
        var md = """
# Sonnet 18

Shall I compare thee to a summer's day?
Thou art more lovely and more temperate:

Rough winds do shake the darling buds of May,
And summer's lease hath all too short a date.
""";
        var vol = TextFormat.ReadLiteraryVolume("sonnet-18", "Sonnet 18", md, ReadingProfile.Multilingual);
        var parallel = new ParallelTrack(
            Slug: "zh-modern",
            Label: "中文对读",
            Badge: "中译",
            Profile: ParallelProfiles.EnZh,
            Lang: Script.Hans,
            Original: Script.Hans,
            Source: "素版示例译文",
            Model: null,
            Granularity: "paragraph",
            Entries:
            [
                new ParallelEntry([vol.Blocks[0].At], ["我怎能把你比作夏日？你比它更可爱，也更温婉："]),
                new ParallelEntry([vol.Blocks[1].At], ["狂风会摇落五月的娇蕾，夏天的租期也未免太短。"]),
            ]);
        vol = vol with { Parallel = [parallel] };
        return new Book("shakespeare", "外文诗", "莎士比亚十四行诗", "William Shakespeare", "summer's day", "英中 53:47 对照阅读示例。", "公有领域底本")
        {
            Era = "明",
            Original = Script.Hans,
            Profile = ReadingProfile.Multilingual,
            Cover = Covers.ForWork("shakespeare", "十四行诗", "dai"),
            Volumes = [vol],
        };
    }
}
