using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Suban;

/// <summary>
/// 素版阅读文体档位：显式声明本书或本卷的排版规制，取代对 Era / Subject 的隐式猜判。
/// <see cref="Auto"/> 保持对灯下既有书目的零改动兼容（现代/民国→ModernProse，小说→Novel，其余→Classical）。
/// </summary>
public enum ReadingProfile
{
    Auto = 0,
    Classical = 1,
    Novel = 2,
    ModernProse = 3,
    Poetry = 4,
    Drama = 5,
    Multilingual = 6,
}

/// <summary>正文的简繁转换策略。书名、介绍等用中文写的说明不受影响。</summary>
public enum ScriptPolicy
{
    /// <summary>照常转换，自动避开带假名的句子。</summary>
    Auto = 0,

    /// <summary>
    /// 中外文混排的教材：没有假名的「写真」「駅」也可能是日文，只转换含中文独有字形（如「这」「说」）的句子。
    /// 用于简体底本；繁体字大多也在日文字集里，繁体底本请用 <see cref="Auto"/> 或 <see cref="Preserve"/>。
    /// </summary>
    MixedForeign = 1,

    /// <summary>外文原典：正文一个字也不换。</summary>
    Preserve = 2,
}

/// <summary>节选里互动图放在哪一段后面。</summary>
public sealed record Placement(string Section, string After, string Kind);

/// <summary>
/// 一部书。介绍、来源、封面和配图都读自 Supabase（本机预览时读 classics/）。
/// <see cref="Phrase"/> 是书里的一句原文，用来当这部书的门面，全角空格分句；载入时核对它确实在书里。
/// <see cref="Subject"/> 是首页的分类。
/// </summary>
public sealed record Book(string Id, string Subject, string Title, string By, string Phrase, string About, string Source)
{
    /// <summary>给读者看的来源说明。底稿里注的本站文件路径读者用不着，里头还带着别的书的书号，那部书暂停时会从这里露出来。</summary>
    public string Origin => System.Text.RegularExpressions.Regex.Replace(Source, @"[（(]classics/[^）)]*[）)]", "");

    /// <summary>成书的年代，源流上从早到晚照这个排。旧题某朝的，照旧题。</summary>
    public required string Era { get; init; }

    /// <summary>底本是简体还是繁体。</summary>
    public string Original { get; init; } = Script.Hant;

    /// <summary>现在显示的是简体还是繁体。</summary>
    public string Lang { get; private init; } = "";

    /// <summary>还没有上架，写着差什么。书目、源流、工作台和增订里都不出现，底稿照样留着。空着就是上架了。</summary>
    public string? Waiting { get; init; }

    /// <summary>无公开版权授权的书：代码层强制禁止公开，仅管理员和在后台开放了它的分组可见，不可恢复公开。</summary>
    public bool Restricted { get; init; }

    /// <summary>赋文和注连写，注在括号里。显示时把两者分开。</summary>
    public bool NotesInline { get; init; }

    /// <summary>显式文体档位；为 <see cref="ReadingProfile.Auto"/> 时由朝代与分类自动推导。</summary>
    public ReadingProfile Profile { get; init; } = ReadingProfile.Auto;

    /// <summary>正文的简繁转换策略，默认自动保护带假名的日文句子。</summary>
    public ScriptPolicy ScriptPolicy { get; init; } = ScriptPolicy.Auto;

    /// <summary>实际生效的文体档位。</summary>
    public ReadingProfile EffectiveProfile => Profile != ReadingProfile.Auto
        ? Profile
        : Library.IsModernEra(Era) ? ReadingProfile.ModernProse
        : Subject is "小说" or "小說" ? ReadingProfile.Novel
        : ReadingProfile.Classical;

    /// <summary>
    /// 是否启用编号脚注、旁注与「注释」节弹出式注释。
    /// 为 null 时沿用默认规则（非书稿的现代、民国与西方近世年代书目自动启用）；设为 true 或 false 时显式覆盖。
    /// </summary>
    public bool? EnableTextbookFootnotes { get; init; }

    /// <summary>本书实际是否启用编号脚注与弹出式注释。</summary>
    public bool UsesTextbookFootnotes => EnableTextbookFootnotes ?? (!IsWork && Library.IsModernEra(Era));

    /// <summary>
    /// 是否对正文中的括号注音（拼音/振假名）启用 &lt;ruby&gt; 排版。
    /// 为 null 时默认启用，仅命中合法注音时才排 ruby，其余全角括号照常作夹注；设为 false 时显式关闭。
    /// </summary>
    public bool? EnableRuby { get; init; }

    /// <summary>本书实际是否启用括号注音（&lt;ruby&gt;）。</summary>
    public bool UsesRuby => EnableRuby ?? true;

    public required BookCover Cover { get; init; }
    public IReadOnlyList<Placement> Placements { get; init; } = [];

    /// <summary>无歧义书名别名、简称或分部名（如《黄帝内经》的「素问」「灵枢」「内经」），供跨书互引与书库检索共用。</summary>
    public IReadOnlyList<string> Aliases { get; init; } = [];

    /// <summary>一句话简介；可选，供开屏、导读卡片或书架提示使用。</summary>
    public string Brief { get; init; } = "";

    public IReadOnlyList<Volume> Volumes { get; init; } = [];
    public IReadOnlyList<Section> Excerpt { get; init; } = [];

    /// <summary>是不是读者书稿（而非古籍）。书稿的地址在 /w/&lt;代号&gt; 下，没有 /full/。</summary>
    public bool IsWork { get; init; }

    public string Url => IsWork ? $"/w/{Id}" : $"/{Id}";

    /// <summary>正文有几卷，提要和序不算。只有一篇的是 1。</summary>
    public int Size => Volumes.Count(v => !Front(v));

    private static bool Front(Volume v) => v.Title is "提要" or "序" or "序跋";

    /// <summary>从正文第一卷开始读，提要和序在目录里。</summary>
    public string FullUrl => IsWork
        ? (Volumes.Count > 0 ? $"{Url}/{Volumes[0].Slug}" : Url)
        : $"{Url}/full/{Volumes.First(v => !Front(v)).Slug}";

    /// <summary>全书的字数。封面影子的深浅照这个来。</summary>
    public int Length { get; private init; }

    public string Words => Length >= 100_000 ? $"约 {Length / 10_000} 万字" : $"约 {Length / 10_000.0:0.#} 万字";

    public Section Section(string title) =>
        Excerpt.SingleOrDefault(s => s.Key == title) ?? throw new InvalidDataException($"《{Title}》节选版没有「{title}」。");

    /// <summary>
    /// 换成简体或繁体。底本就是这种字体的，原文一个字不动；书名和介绍是我们用简体写的，单独换。
    /// </summary>
    public Book In(string lang, ScriptTables scripts)
    {
        string Ours(string s) => lang == Script.Hans ? s : scripts.Convert(s, lang);
        var keep = lang == Original || ScriptPolicy == ScriptPolicy.Preserve;
        string Text(string s) => keep ? s : scripts.Convert(s, lang, ScriptPolicy == ScriptPolicy.MixedForeign);
        // 词汇表的「写真 | しゃしん | 照片」：单看「写真」一格认不出是日文，要看同一行。
        string[] Row(string[] row)
        {
            if (keep) return row;
            var mixed = ScriptPolicy == ScriptPolicy.MixedForeign || row.Any(c => ForeignText.HasKana(c));
            return [.. row.Select(c => scripts.Convert(c, lang, mixed))];
        }
        // 简体底本的异文引的是繁体本子，两种字体混在一起，所以哪一种都要换。
        string Variant(string s) => lang == Original && lang == Script.Hant ? s : scripts.ConvertVariants(s, lang);
        Block One(Block block) => block switch
        {
            Heading h => h with { Text = Text(h.Text) },
            Verse v => v with { Text = Text(v.Text) },
            Note n => n with { Label = Text(n.Label), Text = Text(n.Text) },
            Paragraph p => p with { Text = Text(p.Text) },
            Gloss g => g with { Paragraphs = [.. g.Paragraphs.Select(Ours)] },
            Case c => c with
            {
                Pillars = [.. c.Pillars.Select(Text)],
                Luck = [.. c.Luck.Select(Text)],
                Label = c.Label is null ? null : Text(c.Label),
                Entries = c.Entries.Count == 0 ? [] : [.. c.Entries.Select(e => e with
                {
                    Pillars = [.. e.Pillars.Select(Text)],
                    Label = e.Label is null ? null : Text(e.Label),
                })],
            },
            Table t => t with { Rows = [.. t.Rows.Select(Row)] },
            CommentaryGroup cm => Commentaries.ConvertGroup(cm, lang, scripts),
            Stanza st => st with { Label = st.Label is null ? null : Text(st.Label), Lines = [.. st.Lines.Select(Text)] },
            DramaCue dc => dc with { Text = Text(dc.Text) },
            DramaLine dl => dl with { Aria = dl.Aria is null ? null : Text(dl.Aria), Text = Text(dl.Text) },
            Illustration il => il with { Alt = Ours(il.Alt), Caption = il.Caption is null ? null : Ours(il.Caption) },
            CustomBlock cb => cb.ConvertScript(Text, Ours, keep),
            _ => block,
        };

        var volumes = Volumes.ToDictionary(v => v, v => v with
        {
            Title = Text(v.Title),
            Blocks = [.. v.Blocks.Select(One)],
            Parallel = ParallelTracks.ConvertVolume(v.Parallel, lang, scripts),
        });
        return this with
        {
            Lang = lang,
            Length = Volumes.Sum(v => v.Blocks.Sum(b => Library.PlainText(b).Length)),
            Title = Ours(Title),
            By = Ours(By),
            About = Ours(About),
            Brief = Ours(Brief),
            Source = Ours(Source),
            Phrase = Text(Phrase),
            Volumes = [.. volumes.Values],
            Excerpt = [.. Excerpt.Select(s => s with
            {
                Title = Text(s.Title),
                Volume = volumes[s.Volume],
                Blocks = [.. s.Blocks.Select(One)],
                VariantsFrom = s.VariantsFrom is { } from ? Variant(from) : null,
                Variants = s.Variants is { } variants ? Variant(variants) : null,
            })],
        };
    }
}

/// <summary>完整版的一卷。</summary>
public sealed record Volume(string Slug, string Title, IReadOnlyList<Block> Blocks)
{
    /// <summary>本卷挂接的对照轨道（classics/&lt;书&gt;/parallel/*.md），独立于正文块、不计入原文字数。</summary>
    public IReadOnlyList<ParallelTrack> Parallel { get; init; } = [];

    private static readonly ConditionalWeakTable<IReadOnlyList<Block>, VolumeText> TextCache = new();

    /// <summary>
    /// 整卷连成的一串，用到时现拼，只松松地留着：接连用几次不必重拼，内存一收拾就放掉。
    /// 没变的书跨许多次热刷新一直用着，要是都留住，看过多少卷就多占多少。
    /// </summary>
    private sealed class VolumeText(IReadOnlyList<Block> blocks)
    {
        private WeakReference<string>? _plain;
        private WeakReference<Rune[]>? _runes;

        public string Plain => Kept(ref _plain, () => string.Join('\n', blocks.Where(b => b.At >= 0).Select(Library.PlainText)));
        public Rune[] Runes => Kept(ref _runes, () => [.. Plain.EnumerateRunes()]);

        private static T Kept<T>(ref WeakReference<T>? at, Func<T> make) where T : class
        {
            if (at?.TryGetTarget(out var kept) == true) return kept;
            var made = make();
            at = new(made);
            return made;
        }
    }

    public IEnumerable<Heading> Headings => Blocks.OfType<Heading>();

    /// <summary>整卷连成一串，每段之间隔一个换行。<see cref="Block.At"/> 就是在这一串里的位置。白话释义不计入原文。</summary>
    public string Plain => TextCache.GetValue(Blocks, static b => new VolumeText(b)).Plain;
    public Rune[] Runes => TextCache.GetValue(Blocks, static b => new VolumeText(b)).Runes;
}

/// <summary>节选版的一目。<see cref="Key"/> 是底本里的题目，换了字体也不变；<see cref="Anchor"/> 是它在完整版里所属的篇题。</summary>
public sealed record Section(int Number, string Key, string Title, Volume Volume, string? Anchor, IReadOnlyList<Block> Blocks, string? VariantsFrom, string? Variants);

/// <summary>原文的一段。文字原样保留，只标出它是什么。</summary>
public abstract record Block
{
    /// <summary>
    /// 这一段从本卷第几个字开始。节选版的一段记的也是它在完整版里的位置，所以划线和笔记在两个版本里通用；
    /// 简繁互换字数不变，换了字体也对得上。删节号和图不是原文，是 -1。
    /// </summary>
    public int At { get; init; } = -1;
}
public sealed record Heading(string Id, int Level, string Text) : Block;
/// <summary>被注的原文，如《滴天髓》的句子、珞琭子的赋文。</summary>
public sealed record Verse(string Text) : Block;
/// <summary>注。<see cref="Label"/> 是原书自己标的「原注：」「任氏曰：」，<see cref="AuthorKey"/> 供五色套印与图层筛选。</summary>
public sealed record Note(string Label, string Text, string AuthorKey = "") : Block;
public sealed record Paragraph(string Text) : Block;
/// <summary>灯下所撰或公版原译的白话释义，附在章节题目或卷首下；不计入原文字数、检索与源流引用。</summary>
public sealed record Gloss(IReadOnlyList<string> Paragraphs, string? Source = null, string? Model = null) : Block
{
    /// <summary>展开出处后的说明（兼容旧版无来源或模型的文件）；没有可写的则为空。</summary>
    public string Meta
    {
        get
        {
            var source = Source ?? "";
            if (string.IsNullOrEmpty(Model)) return source;
            var by = Model.StartsWith("原稿", StringComparison.Ordinal) || Model.Contains("公版原译", StringComparison.Ordinal)
                ? Model : $"由 {Model} 撰写";
            return source.Length == 0 ? by : $"{by} · {source}";
        }
    }

    /// <summary>出处收起时露在外面的一句：是不是模型写的、有没有人复核过，不点开也看得到。</summary>
    public string OriginLabel
    {
        get
        {
            var model = Model ?? "";
            var label = model.Contains("公版原译", StringComparison.Ordinal) ? "公版原译"
                : model.Length == 0 || model.StartsWith("原稿", StringComparison.Ordinal) ? "来源"
                : "模型撰写";
            var about = $"{model} {Source}";
            return new[] { "没有人工复核", "尚未人工复核", "未经人工复核" }.Any(s => about.Contains(s, StringComparison.Ordinal))
                ? $"{label} · 未经人工复核"
                : label;
        }
    }
}
/// <summary>命例性别标注；原书未写明男女时取 <see cref="Unknown"/>，排盘同时列出男命与女命推算大运。</summary>
public enum CaseGender
{
    Unknown = 0,
    Male = 1,
    Female = 2,
}

/// <summary>多造合排卡中的单造条目。</summary>
public sealed record CaseEntry(
    IReadOnlyList<string> Pillars,
    CaseGender Gender = CaseGender.Unknown,
    string? Label = null);

/// <summary>命例：四柱和大运，照原书的次序。可附带性别、题签（用于文中派生排盘）及关联多造。</summary>
public sealed record Case(IReadOnlyList<string> Pillars, IReadOnlyList<string> Luck) : Block
{
    public CaseGender Gender { get; init; } = CaseGender.Unknown;
    public string? Label { get; init; }
    public string? AnchorId { get; init; }
    public IReadOnlyList<CaseEntry> Entries { get; init; } = [];
}
public sealed record Table(IReadOnlyList<string[]> Rows) : Block;
public sealed record Elision(int? MissingPage = null) : Block;
/// <summary>现代教材中显式收束栏目框（如「探究与分享」「相关链接」「史料阅读」）的 Markdown 分隔线（---），不计入原文字数与检索。</summary>
public sealed record Divider() : Block;
/// <summary>嵌在正文里的图。</summary>
public sealed record Figure(string Kind) : Block;
/// <summary>诗节 / 词阕 / 楚辞章 / 赋联：保留行内折行，逐行参与 Rune 字位计数。</summary>
public sealed record Stanza(IReadOnlyList<string> Lines, string? Label = null) : Block;

/// <summary>戏曲科介、舞台指示或角色名（如「〔正旦做悲科，唱〕」「HAMLET」）。</summary>
public sealed record DramaCue(string Text) : Block;

/// <summary>戏曲曲牌唱词或戏剧台词；<see cref="Aria"/> 为曲牌名（如「【仙吕·赏花时】」）。</summary>
public sealed record DramaLine(string Text, string? Aria = null, bool IsVerse = false) : Block;

/// <summary>合规范正文插图与古籍原书图版（不计入原文字数与检索，At 保持 -1）。</summary>
public sealed record Illustration(
    string Src,
    string Alt,
    string? Caption = null,
    int? Width = null,
    int? Height = null,
    string? SourceNote = null) : Block;

/// <summary>
/// 宿主扩展块基类：供灯下（如交互图解、3D 经脉、化学式、原书图版）或文脉挂载站点专属块，
/// 无需向素版内核引入业务依赖。默认不计入原文字数（At = -1）。
/// </summary>
public abstract record CustomBlock : Block
{
    public virtual bool HasMath => false;
    public virtual string? LayerKey => null;
    public virtual string? LayerLabel => null;
    public virtual string LayerTone => "qing";
    public virtual IReadOnlyList<string> AssetTags => [];
    public virtual CustomBlock ConvertScript(Func<string, string> convertText, Func<string, string> convertUi, bool sameScript = false) => this;
}


/// <summary>
/// 全部古籍。载入时一次核对完：缺篇、门面句不在正文里、节选文字不在完整版里，都当场报错，不留到打开页面时才发现。
/// </summary>
public sealed partial class Library
{
    /// <summary>源流支持的全部年代次序（含中国朝代与西方近现代世纪）；实际页面只显示已有书的年代。</summary>
    public static readonly string[] Eras =
    [
        "先秦", "春秋", "战国", "先秦至汉", "秦", "汉", "三国", "魏晋", "晋", "南北朝",
        "隋", "唐", "五代", "宋", "辽", "金", "元", "明", "清",
        "17世纪", "18世纪", "19世纪", "民国", "20世纪", "现代",
    ];

    /// <summary>是否为现代或西方近现代散文/专著年代，用于文体、脚注与对照语对的默认推导。</summary>
    public static bool IsModernEra(string? era) => era is "现代" or "民国" or "17世纪" or "18世纪" or "19世纪" or "20世纪";

    /// <summary>窄屏上相邻的年代合用一个通行的名字，这样一行放得下；没有列出的照原名。</summary>
    public static string Period(string era) => era switch
    {
        "春秋" or "战国" => "先秦",
        "先秦至汉" or "秦" or "汉" => "秦汉",
        "三国" or "晋" => "魏晋",
        "隋" or "唐" => "隋唐",
        "辽" or "金" => "辽金",
        "17世纪" or "18世纪" or "19世纪" => "近代",
        _ => era,
    };

    public required IReadOnlyList<Book> Books { get; init; }

    /// <summary>书现在用简体还是繁体。</summary>
    public required string Lang { get; init; }

    public required ScriptTables Scripts { get; init; }

    public string Convert(string text) => Scripts.Convert(text, Lang);

    public Book this[string id] => Find(id) ?? throw new KeyNotFoundException(id);

    public Book? Find(string id) => Books.FirstOrDefault(b => b.Id == id);

    /// <summary>只留下看得见的书。书还是那几部，不重新解析，多一份视图只多一个列表。</summary>
    public Library Only(Func<string, bool> sees) =>
        new() { Books = [.. Books.Where(b => sees(b.Id))], Lang = Lang, Scripts = Scripts };

    /// <summary>
    /// 读一次底本，备好简体和繁体两套。可选传入 <paramref name="attachExtensions"/> 挂载宿主扩展块；
    /// <paramref name="inParallel"/> 是几部书同时读，用满所有 CPU，此时 attachExtensions 会被几个线程同时调用；
    /// <paramref name="kept"/> 里是已经读好的简繁两套，直接拿来用，不再读它的底本。
    /// </summary>
    public static IReadOnlyDictionary<string, Library> Load(
        IReadOnlyList<Book> catalog,
        IReadOnlyDictionary<string, string> texts,
        ScriptTables scripts,
        Func<Book, IReadOnlyDictionary<string, string>, Book>? attachExtensions = null,
        bool inParallel = false,
        IReadOnlyDictionary<string, (Book Hans, Book Hant)>? kept = null)
    {
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var b in catalog)
            if (!seenIds.Add(b.Id))
                throw new InvalidDataException($"书目里重复登记了「{b.Id}」。");

        var shelf = catalog.Where(b => string.IsNullOrEmpty(b.Waiting)).ToList();
        if (shelf.Count == 0)
            throw new InvalidDataException("书目里没有已上架的书。");

        var seenSubjects = new HashSet<string>(StringComparer.Ordinal);
        string? prevSubject = null;
        foreach (var b in shelf)
        {
            if (b.Subject != prevSubject)
            {
                if (!seenSubjects.Add(b.Subject))
                    throw new InvalidDataException($"分类「{b.Subject}」在书目里被拆成了两段。");
                prevSubject = b.Subject;
            }
            if (!Eras.Contains(b.Era))
                throw new InvalidDataException($"《{b.Title}》的年代「{b.Era}」不在支持的朝代次序里。");
        }

        string[] langs = [Script.Hans, Script.Hant];
        var books = langs.ToDictionary(lang => lang, _ => new Book[shelf.Count]);
        var paths = texts.Keys.ToLookup(path => path.Split('/', 2)[0], StringComparer.Ordinal);
        void One(int i)
        {
            if (kept is not null && kept.TryGetValue(shelf[i].Id, out var had))
            {
                (books[Script.Hans][i], books[Script.Hant][i]) = had;
                return;
            }
            // 只拿这部书自己的几篇，读完就丢：宿主的底本可能是压着存的，每取一次都要解开。
            var book = Read(shelf[i], paths[shelf[i].Id].ToDictionary(path => path, path => texts[path], StringComparer.Ordinal), attachExtensions);
            foreach (var lang in langs) books[lang][i] = book.In(lang, scripts);
        }
        if (inParallel) Parallel.For(0, shelf.Count, One);
        else for (var i = 0; i < shelf.Count; i++) One(i);
        return langs.ToDictionary(lang => lang, lang => new Library { Lang = lang, Scripts = scripts, Books = books[lang] });
    }

    private static Book Read(Book book, IReadOnlyDictionary<string, string> texts, Func<Book, IReadOnlyDictionary<string, string>, Book>? attachExtensions)
    {
        // 只有一篇的是 full.md，分卷的在 full/ 里。《素问》在《灵枢》之前，其余按文件名。
        string single = $"{book.Id}/full.md", folder = $"{book.Id}/full/";
        var files = texts.Keys.Where(f => f == single || f.StartsWith(folder, StringComparison.Ordinal))
            .OrderBy(f => f.Contains("/lingshu")).ThenBy(f => f, StringComparer.Ordinal).ToList();
        if (files.Count == 0)
            throw new InvalidDataException($"没有《{book.Title}》的原文。");
        if (files.Count > 1 && files.Contains(single))
            throw new InvalidDataException($"《{book.Title}》同时有 full.md 和 full/*.md，请核对底本。");
        book = book with { Volumes = [.. files.Select(f => ReadVolume(f, texts[f], book.NotesInline))] };
        if (texts.TryGetValue($"{book.Id}/gloss.md", out var gloss))
            book = Glosses.Attach(book, gloss);
        book = Commentaries.Attach(book, texts);
        book = ParallelTracks.Attach(book, texts);

        // 门面句子的分句是我们加的，底本中间可能有标点或括号注音，也可能没有。
        var phrase = new Regex(string.Join(@"\W*", book.Phrase.Split('　').SelectMany(p => p.EnumerateRunes()).Select(r => Regex.Escape(r.ToString()))));
        if (!book.Volumes.SelectMany(v => v.Blocks).Select(b => StripRubyReadings(PlainText(b), book.UsesRuby)).Any(phrase.IsMatch))
            throw new InvalidDataException($"《{book.Title}》里没有「{book.Phrase}」这一句。");

        if (texts.TryGetValue($"{book.Id}/excerpt.md", out var excerpt))
            book = book with { Excerpt = ReadExcerpt(book, excerpt) };
        if (attachExtensions is not null)
            book = attachExtensions(book, texts);
        return book;
    }

    /// <summary>由书稿各卷正文单独组出 Book，不走要求门面句与封面文件的古籍 Read 路径。</summary>
    public static Book FromWork(
        string id, string title, string byline, string about, string subject,
        string original, bool notesInline, string? paletteId,
        IReadOnlyList<(string Slug, string Body)> volumes,
        string displayLang, ScriptTables scripts)
    {
        var parsed = volumes.Select(v => TextFormat.ReadVolume($"{v.Slug}.md", v.Body, notesInline)).ToList();
        var book = new Book(id, subject, title, byline, "", about, "")
        {
            IsWork = true,
            Era = "",
            Original = original is Script.Hant ? Script.Hant : Script.Hans,
            NotesInline = notesInline,
            Cover = Covers.ForWork(id, title, paletteId),
            Volumes = parsed,
        };
        return book.In(displayLang, scripts);
    }

    private static Volume ReadVolume(string file, string text, bool notesInline) =>
        TextFormat.ReadVolume(file, text, notesInline);

    private static int Count(string text) => TextFormat.Count(text);

    private static IReadOnlyList<Section> ReadExcerpt(Book book, string markdown)
    {
        var heads = SectionHead().Matches(markdown);
        return [.. heads.Select((h, i) =>
        {
            var end = i + 1 < heads.Count ? heads[i + 1].Index : markdown.Length;
            var chunks = TextFormat.Chunks(markdown[(h.Index + h.Length)..end]).Where(c => !c.StartsWith("<a id=")).ToList();
            var title = h.Groups[2].Value.Trim();
            string Where() => $"《{book.Title}》节选版「{title}」";

            var source = SectionSource().Match(chunks[0]);
            var volume = book.Volumes.FirstOrDefault(v => source.Success && v.Slug == source.Groups[1].Value)
                ?? throw new InvalidDataException($"{Where()}没有标明卷次，或那一卷不存在。");

            var variants = Variants().Match(chunks[^1]);
            var blocks = TextFormat.Body(chunks.Skip(1).SkipLast(variants.Success ? 1 : 0), c => [TextFormat.Classify(c)]).ToList();
            var first = -1;
            var last = 0;
            for (var k = 0; k < blocks.Count; k++)
            {
                if (blocks[k] is Elision) continue;
                // 同样的话在一卷里可能出现几次，先从上一段往后找。
                var found = IndexIn(volume, blocks[k], last) is >= 0 and var next ? next : IndexIn(volume, blocks[k], 0);
                if (found < 0)
                    throw new InvalidDataException($"{Where()}有一段不在完整版{volume.Title}里：{PlainText(blocks[k])}");
                if (first < 0) first = found;
                last = found;
                var whole = PlainText(volume.Blocks[found]);
                blocks[k] = blocks[k] with { At = volume.Blocks[found].At + Count(whole[..whole.IndexOf(PlainText(blocks[k]), StringComparison.Ordinal)]) };
            }

            foreach (var p in book.Placements.Where(p => p.Section == title))
            {
                var k = p.After == "" ? blocks.Count - 1 : blocks.FindIndex(b => PlainText(b).StartsWith(p.After));
                if (k < 0)
                    throw new InvalidDataException($"{Where()}里没有以「{p.After}」开头的一段，图没有地方放。");
                blocks.Insert(k + 1, new Figure(p.Kind));
            }

            return new Section(
                int.Parse(h.Groups[1].Value), title, title, volume,
                volume.Blocks.Take(first + 1).OfType<Heading>().LastOrDefault()?.Id,
                blocks,
                variants.Success ? variants.Groups[1].Value : null,
                variants.Success ? variants.Groups[2].Value : null);
        })];
    }

    private static int IndexIn(Volume volume, Block block, int from)
    {
        var text = PlainText(block);
        for (var i = from; i < volume.Blocks.Count; i++)
            if (volume.Blocks[i].At >= 0 && volume.Blocks[i] is not Heading && PlainText(volume.Blocks[i]).Contains(text, StringComparison.Ordinal))
                return i;
        return -1;
    }

    public static string PlainText(Block b) => TextFormat.PlainText(b);

    private static string StripRubyReadings(string text, bool usesRuby)
    {
        if (!usesRuby || !text.Contains('（')) return text;
        var rubies = RubySyntax.FindSpans(text);
        if (rubies.Count == 0) return text;
        var runes = text.EnumerateRunes().ToArray();
        var sb = new StringBuilder(text.Length);
        var ri = 0;
        for (var i = 0; i < runes.Length; i++)
        {
            while (ri < rubies.Count && rubies[ri].End <= i) ri++;
            if (ri < rubies.Count && i >= rubies[ri].Open && i < rubies[ri].End) continue;
            sb.Append(runes[i]);
        }
        return sb.ToString();
    }

    [GeneratedRegex(@"^## (\d+)\. (.+)$", RegexOptions.Multiline)]
    private static partial Regex SectionHead();

    [GeneratedRegex(@"^\[.+?\]\(full/([\w-]+)\.md\)$")]
    private static partial Regex SectionSource();

    [GeneratedRegex(@"^[異异]文（(.+?)）：(.+)$", RegexOptions.Singleline)]
    private static partial Regex Variants();
}
