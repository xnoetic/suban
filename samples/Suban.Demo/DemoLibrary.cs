using Suban;

public sealed class DemoLibrary
{
    public ScriptTables Scripts { get; }
    public IReadOnlyDictionary<string, Book> Hans { get; }
    public IReadOnlyDictionary<string, Book> Hant { get; }

    public DemoLibrary()
    {
        Scripts = ScriptTables.LoadDefault();

        var raw = new List<Book>
        {
            BuildClassical(),
            BuildClassicalNotes(),
            BuildNovel(),
            BuildModern(),
            BuildTextbook(),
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

## 四柱命例示意

> 干支配合，五行生克。

原注：以下为虚构教学命例，演示素版四柱排盘与大运、流年交互。

甲子　丙寅　戊辰　庚申
丁卯　戊辰　己巳　庚午　辛未　壬申

原注：原书未标男女与大运的四柱，自动并列男命、女命推算大运与流年。

辛未　辛卯　庚戌　壬午
""";
        var vol = TextFormat.ReadVolume("02.md", md, notesInline: false);
        var blocks = vol.Blocks.ToList();
        blocks.Insert(2, new Gloss(["从前庄周梦见自己变成蝴蝶，欣然自得地飞舞着，完全忘了自己原本是庄周。"], "素版示例白话", "示例"));
        blocks.Insert(3, DemoCommentary("cm-zhuangzi-02"));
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

    private static Book BuildClassicalNotes()
    {
        var md = """
# 楚中笔记选 卷一

王公筠苍（yún cāng）①，莅任楚中（今湖北地）②。夜闻江声，见浅滩有𬶋（héng），踌躇（chóuchú）良久（提示：可留意注音、夹注与编号注释同段并存）。

（旁注：此段为素版自拟文言例句，用以演示古典文体旁注弹出。）

旁注：独立纯文本旁注同样挂接于前段末尾。

原注：古典文体原有的原注段仍保持古注层展示，不被当作旁注吞掉。

## 注释

① 〔筠苍〕人名表字，示例自拟。
② 〔莅任〕到任就职（旧时官场常用语）。
""";
        var vol = TextFormat.ReadVolume("01.md", md, notesInline: false);
        return new Book("biji-demo", "笔记", "楚中笔记选", "素版编", "王公筠苍　莅任楚中", "古典文体启用编号弹出式注释、旁注与生僻字 Ruby 注音的示例。", "示例文本")
        {
            Era = "清",
            Original = Script.Hans,
            Profile = ReadingProfile.Classical,
            EnableTextbookFootnotes = true,
            Cover = Covers.ForWork("biji-demo", "楚中笔记选", "song"),
            Volumes = [vol],
        };
    }

    /// <summary>两种虚拟注本，注文为示例自拟。</summary>
    private static CommentaryGroup DemoCommentary(string id) => new(id,
    [
        new CommentaryEdition("jia", "甲氏", "示例本", Script.Hans, "素版示例", "自拟", [new CommentaryItem("此句总起，下文皆承此而言。")]),
        new CommentaryEdition("yi", "乙氏", "示例本", Script.Hans, "素版示例", "自拟", [new CommentaryItem("读此处宜缓，一字一顿方见其意。")]),
    ]);

    private static Book BuildNovel()
    {
        var md = """
# 红楼梦 前八十回・第二十三回　西厢记妙词通戏语　牡丹亭艳曲警芳心

黛玉自那日见了宝玉之后，心下正自恍惚，行至梨香院墙角上，只听墙内笛韵悠扬，歌声婉转。

> 原来姹紫嫣红开遍，似这般都付与断井颓垣。良辰美景奈何天，赏心乐事谁家院！

听了这两句，不觉心动神摇。欲知后事如何，且听下回分解。
""";
        // 前后各放一回，供目录与上下回链接的长回目换行
        var before = """
# 红楼梦 前八十回・第二十二回　听曲文宝玉悟禅机　制灯谜贾政悲谶语

且听下回分解。
""";
        var after = """
# 红楼梦 前八十回・第二十四回　醉金刚轻财尚义侠　痴女儿遗帕惹相思

且听下回分解。
""";
        Volume[] vols =
        [
            TextFormat.ReadVolume("022.md", before, notesInline: false),
            TextFormat.ReadVolume("023.md", md, notesInline: false),
            TextFormat.ReadVolume("024.md", after, notesInline: false),
        ];
        return new Book("hongloumeng", "小说", "红楼梦", "清 曹雪芹", "姹紫嫣红开遍", "章回小说回目、嵌诗与回末收束示例。", "公有领域底本")
        {
            Era = "清",
            Original = Script.Hans,
            Profile = ReadingProfile.Novel,
            Cover = Covers.ForWork("hongloumeng", "红楼梦", "zhe"),
            Volumes = vols,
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

## 2·1·2 《山居杂记》「旧信」一则

他把《山居杂记》，连同（夹在里面的「旧信」）：「都还给你。」一起推了过来。

「真的？」「真的！」她接过书，（书页已经黄了，）翻到《春》《夏》两篇，低声说：“留着吧。”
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

    // 教材与外语排版示例：正文是素版自写的例句，诗与台词取公有领域作品。
    private static Book BuildTextbook()
    {
        var chinese = """
# 第一课 登高望远

## 预习

朗读下面这首诗，想一想诗人站在哪里。

## 本节聚焦

● 诗人登楼后看到了怎样的景象？

● 尾联如何由写景转向说理？

登楼望远是唐诗常见题材。

▲ 鹳雀楼位置示意

图 1-1

::: 诗
白日依山尽，
黄河入海流。
欲穷千里目，
更上一层楼。
:::

「鹳（guàn）雀楼」在今山西永济，登楼的人踌躇（chóuchú）良久才下来。

> 前两句写所见，
> 后两句写所想。

### 读读写写

依傍　穷尽　踌躇（chóuchú）　苍茫　巍峨　鹳（guàn）雀　登临　眺望

### 小剧场

::: 剧本
〔黄昏，楼上。风很大。〕
甲　你看，河水到了那边就不见了。
乙　（扶着栏杆）再上一层，还看得见。
〔两人上楼。〕

> 碧云天　黄花地，
> 西风紧　北雁南飞。
:::

### 问题思考

诗里哪两个字写出了河水的去向？

换成别的字行不行？说说你的理由。

（1）「依」换成「沿」，读起来有什么不同？

（2）「入」换成「到」呢？

### 作者简介

王之涣，盛唐诗人，今存诗六首。

## 例题 1

一座楼高 $h$，登上一层后视线抬高 $\Delta h$。

解：设原来能看到 $d$ 远。

证明：视线抬高后，地平线随之后移。

所以站得越高，看得越远。

## 练习（1）

1. 默写全诗。

2.基于诗中意象分析登高抒怀的层次。

A. 仄起

B.平起

#### 例 2

一座高台高 $h_0$，求视野半径。
""";
        var foreign = """
# 第二课 Greetings　あいさつ　Приветствие

## Vocabulary and grammar

put　/pʊt/　v. 放；安置

greeting　/ˈɡriːtɪŋ/　n. 问候；招呼（见面时说的第一句话，也可以写在信的开头）

1 Listen and read.

Anna: Good morning, Li Ming. How are you today?

Li Ming：I'm fine, thank you. And you?

1a Read the conversation again and answer the questions about their morning.

When people meet for the first time they usually shake hands and tell each other their names. An unhurried greeting makes the conversation that follows considerably easier.

| 单词 | 音标 | 词性 | 释义 | 页码 |
| morning | /ˈmɔːnɪŋ/ | n. | 早晨；上午 | p. 2 |
| usually | /ˈjuːʒuəli/ | adv. | 通常；经常 | p. 12 |

## Words and Expressions

△exchange　/ɪksˈtʃeɪndʒ/　n. 交换；交流

at last　终于；最终

make an impression　留下好印象

## *Project: Make a greeting card

○ Write a short greeting to a new classmate.

□ Share your card in groups.

- A student greets a friend during a break.

## *Expanding Your World

Greetings vary across cultures and seasons.

## 日语

田中：こんにちは。これは家族の写真（しゃしん）です。

学生：きれいな写真ですね。国語（こくご）の先生はどの方ですか。

私は毎朝六時に起きて、学校へ行く前に食べ物（たべもの）を買います。

「写真」这个词在日语里是「照片」的意思。

## 俄语

А́нна: Здра́вствуйте! Как вас зову́т?

Ива́н: Меня́ зову́т Ива́н. О́чень прия́тно.
""";
        return new Book("textbook-demo", "现代", "教材排版示例", "素版编", "更上一层楼", "课内诗与剧本、注音、词表、例题步骤与英日俄文排版示例。", "示例文本")
        {
            Era = "现代",
            Original = Script.Hans,
            Profile = ReadingProfile.ModernProse,
            Cover = Covers.ForWork("textbook-demo", "教材排版示例", "dai"),
            Volumes =
            [
                TextFormat.ReadVolume("01.md", chinese, notesInline: false),
                TextFormat.ReadVolume("02.md", foreign, notesInline: false),
            ],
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
            Volumes = [vol with { Blocks = [.. vol.Blocks, new Gloss(["上片写暮春景物，下片写墙里墙外两样心情。"], "素版示例", "示例"), DemoCommentary("cm-dielianhua")] }],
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
                new ParallelEntry([vol.Blocks[1].At], ["狂风会摇落五月的娇蕾，夏天的租期也未免太短（不过一季）。"]),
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
