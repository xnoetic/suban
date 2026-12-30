using System.Text.RegularExpressions;

namespace Suban;

/// <summary>
/// 多版本古注与白话释义共用的章节锚点解析器。
/// 支持以下写法：
/// 1. &lt;heading&gt;：全书唯一的 ##/### 原文标题；
/// 2. &lt;volSlug&gt;::&lt;heading&gt;：跨卷重名标题时显式指定卷文件名；
/// 3. &lt;volSlug&gt;::&lt;heading&gt;::&lt;n&gt;：同卷重题按出现次序从 1 计；
/// 4. &lt;volSlug&gt; 或 &lt;VolumeTitle&gt;：挂接于该卷开头（适合整卷无子标题的书）。
/// </summary>
internal static class EnrichmentAnchors
{
    internal readonly record struct AnchorTarget(int VolumeIndex, int AfterBlockIndex);

    /// <summary>「## 锚点」起头的一章，Chunks 是它的正文，至少一段。</summary>
    internal sealed record Section(string Key, AnchorTarget Target, IReadOnlyList<string> Chunks);

    /// <summary>
    /// 从正文起处把一份释义或古注按「## 锚点」分章，对到书里的位置。两种文本只有这一套规矩：
    /// 锚点不能空、不能重复写、都要有正文、都要在书里找得到，也不能换个写法指到同一处。
    /// </summary>
    public static IReadOnlyList<Section> Sections(Book book, IReadOnlyList<string> chunks, int bodyStart, string context)
    {
        var bodies = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var keys = new List<string>();
        for (var i = bodyStart; i < chunks.Count; i++)
        {
            // 标题空着的，末尾那个空格常被编辑器去掉，只剩两个井号，也要认出来。
            if (chunks[i] == "##" || chunks[i].StartsWith("## ", StringComparison.Ordinal))
            {
                var key = chunks[i][2..].Trim();
                if (key.Length == 0)
                    throw new InvalidDataException($"{context}存在空的章节锚点。");
                if (!bodies.TryAdd(key, []))
                    throw new InvalidDataException($"{context}重复写了「{key}」。");
                keys.Add(key);
            }
            else if (keys.Count > 0) bodies[keys[^1]].Add(chunks[i]);
            else throw new InvalidDataException($"{context}正文前缺少「## 章节锚点」。");
        }
        if (keys.Count == 0)
            throw new InvalidDataException($"{context}里没有任何章节。");

        var taken = new HashSet<AnchorTarget>();
        return [.. keys.Select(key =>
        {
            if (bodies[key].Count == 0)
                throw new InvalidDataException($"{context}「{key}」没有正文。");
            var target = Resolve(book, key, context);
            if (!taken.Add(target))
                throw new InvalidDataException($"{context}多条锚点指向同一位置（「{key}」）。");
            return new Section(key, target, bodies[key]);
        })];
    }

    public static AnchorTarget Resolve(Book book, string key, string context)
    {
        var sep = key.IndexOf("::", StringComparison.Ordinal);
        if (sep >= 0)
        {
            var volSlug = key[..sep].Trim();
            var heading = key[(sep + 2)..].Trim();
            int? occurrence = null;
            var index = heading.IndexOf("::", StringComparison.Ordinal);
            if (index >= 0)
            {
                var number = heading[(index + 2)..].Trim();
                if (!int.TryParse(number, System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture, out var n) || n < 1)
                    throw new InvalidDataException($"{context}里的「{key}」重题序号应从 1 起。");
                occurrence = n;
                heading = heading[..index].Trim();
            }
            if (volSlug.Length == 0 || heading.Length == 0)
                throw new InvalidDataException($"{context}里的锚点「{key}」格式不正确，应为「卷文件名::标题」。");

            var volIdx = FindVolumeBySlug(book, volSlug);
            if (volIdx < 0)
                throw new InvalidDataException($"{context}指定的卷「{volSlug}」不存在。");

            var blocks = book.Volumes[volIdx].Blocks;
            var hits = new List<int>();
            for (var i = 0; i < blocks.Count; i++)
                if (blocks[i] is Heading h && h.Text == heading)
                    hits.Add(i);

            if (occurrence is int which)
            {
                if (hits.Count < 2 || which > hits.Count)
                    throw new InvalidDataException($"{context}里的「{key}」不是有效重题，卷内出现 {hits.Count} 处。");
                return new AnchorTarget(volIdx, hits[which - 1]);
            }
            return hits.Count switch
            {
                0 => throw new InvalidDataException($"{context}里的「{key}」在卷「{volSlug}」目录里找不到。"),
                1 => new AnchorTarget(volIdx, hits[0]),
                _ => throw new InvalidDataException($"{context}里的「{key}」在卷「{volSlug}」内重名（出现 {hits.Count} 处），请在标题后加 ::1、::2 等序号。"),
            };
        }

        var headingHits = new List<AnchorTarget>();
        for (var vi = 0; vi < book.Volumes.Count; vi++)
        {
            var blocks = book.Volumes[vi].Blocks;
            for (var bi = 0; bi < blocks.Count; bi++)
                if (blocks[bi] is Heading h && h.Text == key)
                    headingHits.Add(new AnchorTarget(vi, bi));
        }
        if (headingHits.Count == 1) return headingHits[0];
        if (headingHits.Count > 1)
            throw new InvalidDataException($"{context}里的「{key}」跨卷重名（出现 {headingHits.Count} 处），请改用「<卷文件名>::{key}」。");

        var bySlug = FindVolumeBySlug(book, key);
        if (bySlug >= 0) return new AnchorTarget(bySlug, -1);

        var byTitle = new List<int>();
        for (var vi = 0; vi < book.Volumes.Count; vi++)
            if (book.Volumes[vi].Title == key)
                byTitle.Add(vi);

        return byTitle.Count switch
        {
            1 => new AnchorTarget(byTitle[0], -1),
            > 1 => throw new InvalidDataException($"{context}里的卷名「{key}」重名，请改用卷文件名。"),
            _ => throw new InvalidDataException($"{context}里的「{key}」在原文目录里找不到。"),
        };
    }

    public static int FindVolumeBySlug(Book book, string slug)
    {
        for (var i = 0; i < book.Volumes.Count; i++)
            if (book.Volumes[i].Slug == slug)
                return i;
        return -1;
    }

    public static List<string> Chunks(string text) =>
        [.. text.Split("\n\n", StringSplitOptions.RemoveEmptyEntries).Select(c => c.Trim('\n')).Where(c => c != "")];

    public static (Dictionary<string, string> Meta, int NextIndex) ReadMeta(IReadOnlyList<string> chunks, int start)
    {
        var meta = new Dictionary<string, string>(StringComparer.Ordinal);
        var i = start;
        while (i < chunks.Count)
        {
            var lines = chunks[i].Split('\n');
            if (!lines.All(l => l.StartsWith("- ", StringComparison.Ordinal)))
                break;

            foreach (var raw in lines)
            {
                var line = raw[2..].Trim();
                var colon = line.IndexOfAny(['：', ':']);
                if (colon <= 0) continue;
                var k = line[..colon].Trim();
                var v = line[(colon + 1)..].Trim();
                if (k.Length > 0 && v.Length > 0) meta[k] = v;
            }
            i++;
        }
        return (meta, i);
    }
}

/// <summary>白话释义（gloss.md）解析与挂载，兼容无头部元信息的旧版文件。</summary>
internal static class Glosses
{
    public static Book Attach(Book book, string markdown)
    {
        var chunks = EnrichmentAnchors.Chunks(markdown);
        if (chunks.Count == 0 || !chunks[0].StartsWith("# ", StringComparison.Ordinal))
            throw new InvalidDataException($"《{book.Title}》的白话释义开头没有书名。");

        var (meta, bodyStart) = EnrichmentAnchors.ReadMeta(chunks, 1);
        var source = meta.GetValueOrDefault("来源");
        var model = meta.GetValueOrDefault("模型");

        var byTarget = EnrichmentAnchors.Sections(book, chunks, bodyStart, $"《{book.Title}》的白话释义")
            .ToDictionary(x => x.Target, x => x.Chunks);

        var volumes = book.Volumes.Select((v, vi) =>
        {
            var next = new List<Block>(v.Blocks.Count + 4);
            if (byTarget.TryGetValue(new(vi, -1), out var volGloss))
                next.Add(new Gloss(volGloss, source, model));
            for (var bi = 0; bi < v.Blocks.Count; bi++)
            {
                next.Add(v.Blocks[bi]);
                if (byTarget.TryGetValue(new(vi, bi), out var secGloss))
                    next.Add(new Gloss(secGloss, source, model));
            }
            return v with { Blocks = next };
        }).ToList();

        return book with { Volumes = volumes };
    }
}

/// <summary>古注的一段：可为所注原句引用（Quote），或普通注家正文（带可选「注家名曰：」前缀）。</summary>
public sealed record CommentaryItem(string Text, bool IsQuote = false, string? Label = null, bool IsHeading = false);

/// <summary>同一章节下挂接的单个古注版本。</summary>
public sealed record CommentaryEdition(
    string Slug,
    string Author,
    string Version,
    string Original,
    string Source,
    string Copyright,
    IReadOnlyList<CommentaryItem> Items,
    string DisplayLang = "",
    string Title = "");

/// <summary>同一章节下汇集的历代古注组；不计入原文字数、检索与源流引用。</summary>
public sealed partial record CommentaryGroup(string AnchorId, IReadOnlyList<CommentaryEdition> Editions) : Block
{
    /// <summary>标签上用的短名：「清·黄元御（字坤载，昌邑人）」只写「黄元御」，三位以上只写头一位加「等」。同组里短名相同的，带上注本名，保证各不相同。全名在「底本与来源」里。</summary>
    public IReadOnlyList<string> ShortNames
    {
        get
        {
            var names = Editions.Select(e => ShortName(e.Author)).ToArray();
            foreach (var same in Enumerable.Range(0, names.Length).GroupBy(i => names[i]).Where(g => g.Count() > 1).Select(g => g.ToList()).ToList())
            {
                var labels = Distinguish([.. same.Select(i => Editions[i])]);
                for (var k = 0; k < same.Count; k++) names[same[k]] += labels[k];
            }
            return names;
        }
    }

    /// <summary>先用注本名，再用版本里的书名；《正统道藏》一类丛书名各本相同，分不开就不用。书名也相同的，添上卷数，最后才编号。</summary>
    private static IReadOnlyList<string> Distinguish(IReadOnlyList<CommentaryEdition> editions)
    {
        var works = editions.Select(e =>
        {
            var title = Aside().Replace(e.Title, "").Trim();
            return title.Length == 0 || e.Title == e.Author ? "" : $"《{title.Trim('《', '》')}》";
        }).ToList();
        var books = editions.Select(e => BookTitle().Match(e.Version).Value).ToList();
        var juan = editions.Select((e, i) => works[i] + JuanCount().Match(e.Version).Value).ToList();
        foreach (var labels in new[] { works, books, juan })
            if (labels.All(l => l.Length > 0) && labels.Distinct().Count() == labels.Count)
                return labels;
        return [.. editions.Select((_, i) => $"（{i + 1}）")];
    }

    private static string ShortName(string author)
    {
        var people = Aside().Replace(author, "").Split(['、', '，', '；'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !NotPerson().IsMatch(p))
            .Select(Person)
            .Where(p => p.Length > 0)
            .ToList();
        return people.Count switch
        {
            0 => author,
            <= 2 => string.Join("、", people),
            _ => people[0].TrimEnd('等') + "等",
        };
    }

    private static string Person(string text)
    {
        var era = EraPrefix().Match(text);
        // 名前若还有籍贯（「梁溪 王旭高」），只取末尾的人名
        var name = Role().Replace(text[era.Length..], "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "";
        // 帝王只剩庙号就认不出是谁，朝代留着：唐玄宗
        return era.Groups["era"].Success && name.Length == 2 && name[1] is ('宗' or '帝') ? era.Groups["era"].Value + name : name;
    }

    [GeneratedRegex("（[^（）]*）|\\([^()]*\\)")]
    private static partial Regex Aside();
    [GeneratedRegex("^(?:卷[题題]|编者|編者|附)")]
    private static partial Regex NotPerson();
    [GeneratedRegex("^(?:原?[旧舊]?[题題]\\s*)?(?:(?<era>先秦|战国|秦|西汉|东汉|汉|漢|三国|曹魏|魏|吴|西晋|东晋|晋|晉|南朝\\S?|刘宋|齐|梁|陈|北魏|北齐|北周|隋|唐|五代\\S{0,2}|后蜀|南唐|北宋|南宋|宋末元初|宋元之际|宋|辽|金|元|明清|明|清末|清|民国|日本江[户戶])[·・\\s]+)?")]
    private static partial Regex EraPrefix();
    [GeneratedRegex("\\s*(?:奉[敕勅])?(?:次注|撰注|集注|集解|正义|释文|分章正误|重订增改|校正|正[仪儀]|[辑輯][订訂]|[辑輯]|撰|著|注|编|集|记|跋)$")]
    private static partial Regex Role();
    [GeneratedRegex("《[^《》]+》")]
    private static partial Regex BookTitle();
    [GeneratedRegex("[一二三四五六七八九十百]+卷")]
    private static partial Regex JuanCount();
}

/// <summary>多版本古注（classics/&lt;书&gt;/commentaries/&lt;slug&gt;.md）解析与挂载。</summary>
internal static partial class Commentaries
{
    private static readonly string[] RequiredMeta = ["注者", "版本", "原字", "来源", "版权"];

    public static Book Attach(Book book, IReadOnlyDictionary<string, string> texts)
    {
        var prefix = $"{book.Id}/commentaries/";
        var files = texts.Keys
            .Where(k => k.StartsWith(prefix, StringComparison.Ordinal) && k.EndsWith(".md", StringComparison.Ordinal))
            .Select(k => (Key: k, Rel: k[prefix.Length..]))
            .Where(x => !x.Rel.Contains('/') && !x.Rel.Equals("README.md", StringComparison.OrdinalIgnoreCase))
            .OrderBy(x => x.Rel, StringComparer.Ordinal)
            .ToList();

        if (files.Count == 0) return book;

        var byTarget = new Dictionary<EnrichmentAnchors.AnchorTarget, List<CommentaryEdition>>();
        foreach (var (key, rel) in files)
        {
            var slug = Path.GetFileNameWithoutExtension(rel);
            if (!SlugPattern().IsMatch(slug))
                throw new InvalidDataException($"《{book.Title}》的古注文件名「{rel}」须为小写字母、数字、连字符或下划线。");

            var parsed = Parse(book, slug, texts[key]);
            foreach (var (target, edition) in parsed)
            {
                if (!byTarget.TryGetValue(target, out var list))
                {
                    list = [];
                    byTarget[target] = list;
                }
                if (list.Any(e => e.Slug == edition.Slug))
                    throw new InvalidDataException($"《{book.Title}》的古注「{slug}」多条锚点指向同一位置。");
                list.Add(edition);
            }
        }

        if (byTarget.Count == 0) return book;

        var volumes = book.Volumes.Select((v, vi) =>
        {
            var next = new List<Block>(v.Blocks.Count + 4);
            var startAt = 0;
            if (byTarget.TryGetValue(new(vi, -1), out var volEditions))
            {
                // 卷首若已有白话释义，把古注组放在白话释义之后、原文正文之前。
                while (startAt < v.Blocks.Count && v.Blocks[startAt] is Gloss)
                    next.Add(v.Blocks[startAt++]);
                next.Add(new CommentaryGroup($"cm-{v.Slug}-top", volEditions));
            }

            for (var bi = startAt; bi < v.Blocks.Count; bi++)
            {
                var block = v.Blocks[bi];
                next.Add(block);
                if (!byTarget.TryGetValue(new(vi, bi), out var secEditions)) continue;

                // 若该标题下紧跟白话释义，把古注组放在白话释义之后、原文正文之前。
                while (bi + 1 < v.Blocks.Count && v.Blocks[bi + 1] is Gloss)
                {
                    bi++;
                    next.Add(v.Blocks[bi]);
                }
                var anchor = block is Heading h ? h.Id : $"b{bi}";
                next.Add(new CommentaryGroup($"cm-{v.Slug}-{anchor}", secEditions));
            }
            return v with { Blocks = next };
        }).ToList();

        return book with { Volumes = volumes };
    }

    public static CommentaryGroup ConvertGroup(CommentaryGroup group, string lang, ScriptTables scripts)
    {
        string Ours(string s) => lang == Script.Hans ? s : scripts.Convert(s, lang);
        return group with
        {
            Editions =
            [
                .. group.Editions.Select(e =>
                {
                    string Text(string s) => lang == e.Original ? s : scripts.Convert(s, lang);
                    return e with
                    {
                        Author = Ours(e.Author),
                        Version = Ours(e.Version),
                        Source = Ours(e.Source),
                        Copyright = Ours(e.Copyright),
                        DisplayLang = lang,
                        Title = Ours(e.Title),
                        Items =
                        [
                            .. e.Items.Select(item => new CommentaryItem(
                                Text(item.Text),
                                item.IsQuote,
                                item.Label is { } lbl ? Text(lbl) : null, item.IsHeading)),
                        ],
                    };
                }),
            ],
        };
    }

    private static List<(EnrichmentAnchors.AnchorTarget Target, CommentaryEdition Edition)> Parse(Book book, string slug, string markdown)
    {
        var context = $"《{book.Title}》古注「{slug}」";
        var chunks = EnrichmentAnchors.Chunks(markdown);
        if (chunks.Count == 0 || !chunks[0].StartsWith("# ", StringComparison.Ordinal))
            throw new InvalidDataException($"{context}开头缺少「# 书名 · 注本名」。");

        var (meta, bodyStart) = EnrichmentAnchors.ReadMeta(chunks, 1);
        foreach (var field in RequiredMeta)
            if (!meta.ContainsKey(field))
                throw new InvalidDataException($"{context}头部缺少必填项「- {field}：」。");

        // 「# 书名 · 注本名」里的注本名；没有分隔号的整行都是
        var head = chunks[0][2..].Trim();
        var cut = head.IndexOf(" · ", StringComparison.Ordinal);
        var title = cut < 0 ? head : head[(cut + 3)..].Trim();

        var original = meta["原字"];
        if (original is not (Script.Hant or Script.Hans))
            throw new InvalidDataException($"{context}的「原字」须为 {Script.Hant} 或 {Script.Hans}，现在是「{original}」。");

        var author = meta["注者"];
        var version = meta["版本"];
        var source = meta["来源"];
        var copyright = meta["版权"];

        return [.. EnrichmentAnchors.Sections(book, chunks, bodyStart, context)
            .Select(x => (x.Target, new CommentaryEdition(slug, author, version, original, source, copyright, [.. x.Chunks.Select(ParseItem)], Title: title)))];
    }

    private static CommentaryItem ParseItem(string chunk)
    {
        if (chunk.StartsWith("### ", StringComparison.Ordinal))
            return new CommentaryItem(chunk[4..], IsHeading: true);
        if (chunk.StartsWith("> ", StringComparison.Ordinal) || chunk == ">")
        {
            var lines = chunk.Split('\n').Select(l => l.StartsWith("> ", StringComparison.Ordinal) ? l[2..] : l.TrimStart('>').TrimStart());
            return new CommentaryItem(string.Join('\n', lines).Trim(), IsQuote: true);
        }
        var lead = AuthorLead().Match(chunk);
        if (lead.Success)
            return new CommentaryItem(chunk[lead.Length..].TrimStart(), IsQuote: false, Label: lead.Value);
        return new CommentaryItem(chunk);
    }

    [GeneratedRegex(@"^[a-z0-9][a-z0-9_-]*$")]
    private static partial Regex SlugPattern();

    [GeneratedRegex(@"^(?!(?:故|或|又|乃|復|复|今|昔|經|经|傳|传|子|書|书|詩|诗|易|禮|礼|問|问|答|對|对|或問|或问|所謂|所谓)(?:曰|：|:))[\u4e00-\u9fff·]{1,8}(?:曰[：:]|氏[：:]|注[：:]|疏[：:]|云[：:])")]
    private static partial Regex AuthorLead();
}
