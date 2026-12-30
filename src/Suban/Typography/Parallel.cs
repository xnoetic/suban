using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Suban;

/// <summary>对照阅读语对光学配比档位。</summary>
public static class ParallelProfiles
{
    /// <summary>古文 ↔ 白话（44:56，左宋体稍大、右黑体稍收）。</summary>
    public const string ClassicalModern = "classical-modern";

    /// <summary>英文 / 拉丁语系 ↔ 中文（53:47，左衬线左齐断字、右宋体等重）。</summary>
    public const string EnZh = "en-zh";

    /// <summary>等权双本对读（50:50，如双译本或经注双本）。</summary>
    public const string Equal = "equal";

    public static bool IsValid(string value) =>
        value is ClassicalModern or EnZh or Equal;
}

/// <summary>对照轨道中的一条对齐单元：将一个或多个原文块（按 Block.At 锚定）与对应译文段落配对。</summary>
public sealed record ParallelEntry(
    IReadOnlyList<int> BlockAts,
    IReadOnlyList<string> Paragraphs);

/// <summary>
/// 一条挂接在卷上的对照轨道（源自 classics/&lt;书&gt;/parallel/&lt;slug&gt;.md）。
/// 独立于 <see cref="Volume.Blocks"/> 存储，不计入原文字数、检索与源流引用，保证零字符偏移。
/// </summary>
public sealed record ParallelTrack(
    string Slug,
    string Label,
    string Badge,
    string Profile,
    string Lang,
    string Original,
    string Source,
    string? Model,
    string Granularity,
    IReadOnlyList<ParallelEntry> Entries);

/// <summary>随 #reader-meta 下发的单条对照对齐项。</summary>
public sealed record ParallelEntryDto(
    [property: JsonPropertyName("ats")] IReadOnlyList<int> BlockAts,
    [property: JsonPropertyName("texts")] IReadOnlyList<string> Texts);

/// <summary>随 #reader-meta 下发的一条对照轨道。</summary>
public sealed record ParallelTrackDto(
    [property: JsonPropertyName("slug")] string Slug,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("badge")] string Badge,
    [property: JsonPropertyName("profile")] string Profile,
    [property: JsonPropertyName("lang")] string Lang,
    [property: JsonPropertyName("source")] string Source,
    [property: JsonPropertyName("model"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Model,
    [property: JsonPropertyName("granularity")] string Granularity,
    [property: JsonPropertyName("fromGloss"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool FromGloss,
    [property: JsonPropertyName("entries")] IReadOnlyList<ParallelEntryDto> Entries);

/// <summary>随 #reader-meta 下发的本页对照元数据。</summary>
public sealed record ParallelMetaDto(
    [property: JsonPropertyName("sourceLabel")] string SourceLabel,
    [property: JsonPropertyName("sourceBadge")] string SourceBadge,
    [property: JsonPropertyName("sourceLang")] string SourceLang,
    [property: JsonPropertyName("sourceKind")] string SourceKind,
    [property: JsonPropertyName("tracks")] IReadOnlyList<ParallelTrackDto> Tracks);

/// <summary>
/// 对照轨道（classics/&lt;书&gt;/parallel/&lt;slug&gt;.md）解析、校验、简繁转换与自动白话对照推导。
/// 原文底稿一字不改；启动与 push 时全量校验锚点与段数匹配，不合则拒绝加载。
/// </summary>
public static partial class ParallelTracks
{
    public const string RawOriginal = "raw";

    public static Book Attach(Book book, IReadOnlyDictionary<string, string> texts)
    {
        var prefix = $"{book.Id}/parallel/";
        var files = texts.Keys
            .Where(k => k.StartsWith(prefix, StringComparison.Ordinal) && k.EndsWith(".md", StringComparison.Ordinal))
            .Select(k => (Key: k, Rel: k[prefix.Length..]))
            .Where(x => !x.Rel.Contains('/') && !x.Rel.Equals("README.md", StringComparison.OrdinalIgnoreCase))
            .OrderBy(x => x.Rel, StringComparer.Ordinal)
            .ToList();

        if (files.Count == 0) return book;

        var byVolume = new Dictionary<int, List<ParallelTrack>>();
        foreach (var (key, rel) in files)
        {
            var slug = Path.GetFileNameWithoutExtension(rel);
            if (!SlugPattern().IsMatch(slug))
                throw new InvalidDataException($"《{book.Title}》的对照文件名「{rel}」须为小写字母、数字、连字符或下划线。");

            var parsedByVol = Parse(book, slug, texts[key]);
            foreach (var (volIdx, track) in parsedByVol)
            {
                if (!byVolume.TryGetValue(volIdx, out var list))
                {
                    list = [];
                    byVolume[volIdx] = list;
                }
                list.Add(track);
            }
        }

        if (byVolume.Count == 0) return book;

        var volumes = book.Volumes.Select((v, vi) =>
            byVolume.TryGetValue(vi, out var tracks) ? v with { Parallel = tracks } : v).ToList();
        return book with { Volumes = volumes };
    }

    public static IReadOnlyList<ParallelTrack> ConvertVolume(
        IReadOnlyList<ParallelTrack> tracks,
        string lang,
        ScriptTables scripts)
    {
        if (tracks.Count == 0) return tracks;
        string Ours(string s) => lang == Script.Hans ? s : scripts.Convert(s, lang);

        return
        [
            .. tracks.Select(t =>
            {
                var convertBody = t.Original is Script.Hans or Script.Hant;
                string Body(string s) => !convertBody || lang == t.Original ? s : scripts.Convert(s, lang);
                var displayLang = convertBody ? lang : t.Lang;
                return t with
                {
                    Label = Ours(t.Label),
                    Badge = Ours(t.Badge),
                    Source = Ours(t.Source),
                    Model = t.Model is { Length: > 0 } m ? Ours(m) : t.Model,
                    Lang = displayLang,
                    Entries =
                    [
                        .. t.Entries.Select(e => e with
                        {
                            Paragraphs = [.. e.Paragraphs.Select(Body)],
                        }),
                    ],
                };
            }),
        ];
    }

    /// <summary>
    /// 组装当前阅读页（完整卷或节选）的对照元数据。
    /// 优先展示显式 parallel/*.md 轨道；若本页含白话释义（Gloss）且未被同名显式轨道覆盖，
    /// 自动推导一条「白话释义」对照轨道，让存量带白话的古籍开箱即用经传对卷模式。
    /// </summary>
    public static ParallelMetaDto? BuildPageMeta(
        Book book,
        Volume volume,
        bool inExcerpt,
        IReadOnlyList<Block> blocks,
        VolumeAnnotations annotations)
    {
        var visibleAts = new HashSet<int>(blocks.Where(b => b.At >= 0 && !annotations.AbsorbedSet.Contains(b.At)).Select(b => b.At));
        var tracks = new List<ParallelTrackDto>();

        foreach (var track in volume.Parallel)
        {
            var entries = new List<ParallelEntryDto>();
            foreach (var entry in track.Entries)
            {
                if (!inExcerpt)
                {
                    if (entry.BlockAts.Any(visibleAts.Contains))
                        entries.Add(new(entry.BlockAts, entry.Paragraphs));
                    continue;
                }

                var matched = entry.BlockAts.Where(visibleAts.Contains).ToList();
                if (matched.Count > 0)
                    entries.Add(new(matched, entry.Paragraphs));
            }
            if (entries.Count == 0) continue;

            tracks.Add(new(
                track.Slug,
                track.Label,
                track.Badge,
                track.Profile,
                track.Lang,
                track.Source,
                track.Model,
                track.Granularity,
                FromGloss: false,
                entries));
        }

        // 若本页存在白话释义（Gloss）且尚无 slug="gloss" 显式对照轨，自动合成白话对照轨
        if (tracks.All(t => t.Slug != "gloss"))
        {
            var glossTrack = BuildGlossFallback(book, blocks, annotations);
            if (glossTrack is not null)
                tracks.Add(glossTrack);
        }

        if (tracks.Count == 0) return null;

        var (sourceLabel, sourceBadge, sourceLang, sourceKind) = DetectSourceMeta(book, blocks, annotations);
        return new(sourceLabel, sourceBadge, sourceLang, sourceKind, tracks);
    }

    private static ParallelTrackDto? BuildGlossFallback(
        Book book,
        IReadOnlyList<Block> blocks,
        VolumeAnnotations annotations)
    {
        var entries = new List<ParallelEntryDto>();
        string? source = null;
        string? model = null;

        for (var i = 0; i < blocks.Count; i++)
        {
            if (blocks[i] is not Gloss g || g.Paragraphs.Count == 0) continue;
            source ??= g.Source;
            model ??= g.Model;

            // 收集紧随该白话块之后、直到下一个白话块或同/更高级标题前的可对齐原文块
            var anchorLevel = i > 0 && blocks[i - 1] is Heading prevHeading ? prevHeading.Level : 0;
            var targets = new List<int>();
            var skippingLevel = 0;
            for (var j = i + 1; j < blocks.Count; j++)
            {
                var b = blocks[j];
                if (b is Gloss) break;
                if (b is Heading h)
                {
                    if (anchorLevel > 0 && h.Level <= anchorLevel) break;
                    if (j + 1 < blocks.Count && blocks[j + 1] is Gloss) break;
                    if (skippingLevel > 0 && h.Level <= skippingLevel) skippingLevel = 0;
                    if (IsFootnoteSectionHeading(h.Text))
                    {
                        skippingLevel = h.Level;
                        continue;
                    }
                    continue;
                }
                if (skippingLevel > 0) continue;
                if (IsAlignableBlock(b, annotations.AbsorbedSet))
                    targets.Add(b.At);
            }

            if (targets.Count == 0) continue;

            // 存量白话多为整节导读，段数恰好相同也不代表逐段对译，一律整节对读；
            // 真正逐段的译文请写 parallel/<slug>.md，由校验保证段数。
            entries.Add(new(targets, g.Paragraphs));
        }

        if (entries.Count == 0) return null;

        var isHans = book.Lang != Script.Hant;
        var label = isHans ? "白话释义" : "白話釋義";
        var badge = isHans ? "随章对读" : "隨章對讀";
        var metaSource = string.IsNullOrEmpty(source)
            ? (isHans ? "灯下白话释义" : "燈下白話釋義")
            : source;

        return new(
            Slug: "gloss",
            Label: label,
            Badge: badge,
            Profile: ParallelProfiles.ClassicalModern,
            Lang: book.Lang,
            Source: metaSource,
            Model: model,
            Granularity: "section",
            FromGloss: true,
            Entries: entries);
    }

    private static (string Label, string Badge, string Lang, string Kind) DetectSourceMeta(
        Book book,
        IReadOnlyList<Block> blocks,
        VolumeAnnotations annotations)
    {
        var latin = 0;
        var cjk = 0;
        foreach (var b in blocks)
        {
            if (!IsAlignableBlock(b, annotations.AbsorbedSet)) continue;
            foreach (var r in Library.PlainText(b).EnumerateRunes())
            {
                if (r.Value is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z')) latin++;
                else if (r.Value is >= 0x4E00 and <= 0x9FFF) cjk++;
            }
            if (latin + cjk >= 400) break;
        }

        if (latin > cjk && latin >= 20)
            return ("English", "原文", "en", "en");
        if (book.Era is "现代" or "民国")
            return ("原文", "正文", book.Lang, "modern");
        return ("原文", "古文底本", book.Lang, "classical");
    }

    private static List<(int VolumeIndex, ParallelTrack Track)> Parse(Book book, string slug, string markdown)
    {
        var context = $"《{book.Title}》对照「{slug}」";
        var chunks = EnrichmentAnchors.Chunks(markdown);
        if (chunks.Count == 0 || !chunks[0].StartsWith("# ", StringComparison.Ordinal))
            throw new InvalidDataException($"{context}开头缺少「# 书名 · 对照名」。");

        var (meta, bodyStart) = EnrichmentAnchors.ReadMeta(chunks, 1);
        if (!meta.TryGetValue("轨道", out var label) || label.Length == 0)
            throw new InvalidDataException($"{context}头部缺少必填项「- 轨道：」。");

        var badge = meta.GetValueOrDefault("副标") ?? "";
        var lang = meta.GetValueOrDefault("语言") ?? Script.Hans;
        var original = meta.GetValueOrDefault("原字") ?? (IsChineseLang(lang) ? lang : RawOriginal);
        if (original is not (Script.Hans or Script.Hant or RawOriginal))
            throw new InvalidDataException($"{context}的「原字」须为 {Script.Hans}、{Script.Hant} 或 {RawOriginal}，现在是「{original}」。");

        var granularity = meta.GetValueOrDefault("对齐") ?? "paragraph";
        if (granularity is not ("paragraph" or "section"))
            throw new InvalidDataException($"{context}的「对齐」须为 paragraph 或 section，现在是「{granularity}」。");

        var profile = meta.GetValueOrDefault("语对") ?? InferProfile(book, lang);
        if (!ParallelProfiles.IsValid(profile))
            throw new InvalidDataException($"{context}的「语对」须为 {ParallelProfiles.ClassicalModern}、{ParallelProfiles.EnZh} 或 {ParallelProfiles.Equal}，现在是「{profile}」。");

        var source = meta.GetValueOrDefault("来源") ?? "";
        var model = meta.GetValueOrDefault("模型");

        var sections = EnrichmentAnchors.Sections(book, chunks, bodyStart, context);
        var entriesByVol = new Dictionary<int, List<ParallelEntry>>();
        var absorbedByVol = new Dictionary<int, IReadOnlySet<int>>();

        // 上级标题与下级标题可以各写一节：上级只管到下一个锚点为止，同一段原文不会配两份译文。
        var anchors = sections.Select(s => (s.Target.VolumeIndex, s.Target.AfterBlockIndex)).ToHashSet();

        foreach (var section in sections)
        {
            var vol = book.Volumes[section.Target.VolumeIndex];
            if (!absorbedByVol.TryGetValue(section.Target.VolumeIndex, out var absorbed))
            {
                absorbed = TextbookFootnotes.Extract(book, vol).AbsorbedBlockAts;
                absorbedByVol[section.Target.VolumeIndex] = absorbed;
            }
            var alignable = CollectSectionAlignableBlocks(vol.Blocks, section.Target.AfterBlockIndex, absorbed,
                i => anchors.Contains((section.Target.VolumeIndex, i)));
            if (alignable.Count == 0)
                throw new InvalidDataException($"{context}的「{section.Key}」下找不到可对齐的正文段落。");

            if (!entriesByVol.TryGetValue(section.Target.VolumeIndex, out var list))
            {
                list = [];
                entriesByVol[section.Target.VolumeIndex] = list;
            }

            if (granularity == "section")
            {
                list.Add(new([.. alignable.Select(b => b.At)], section.Chunks));
            }
            else
            {
                if (section.Chunks.Count != alignable.Count)
                    throw new InvalidDataException(
                        $"{context}的「{section.Key}」有 {section.Chunks.Count} 段译文，但原文该节有 {alignable.Count} 段可对齐正文。如为整节概译，请在文件头写「- 对齐：section」。");
                for (var i = 0; i < alignable.Count; i++)
                    list.Add(new([alignable[i].At], [section.Chunks[i]]));
            }
        }

        return
        [
            .. entriesByVol.Select(kv => (kv.Key, new ParallelTrack(
                slug, label, badge, profile, lang, original, source, model, granularity, kv.Value))),
        ];
    }

    /// <summary>收集锚点之下所属小节的全部可对齐原文块（段落、经文、注），遇同/更高级标题或下一个锚点停止，并跳过注释子节。</summary>
    internal static List<Block> CollectSectionAlignableBlocks(
        IReadOnlyList<Block> blocks,
        int afterBlockIndex,
        IReadOnlySet<int>? absorbed = null,
        Func<int, bool>? isAnchor = null)
    {
        var anchorLevel = afterBlockIndex >= 0 && blocks[afterBlockIndex] is Heading ah ? ah.Level : 0;
        var result = new List<Block>();
        var skippingLevel = 0;
        for (var i = afterBlockIndex + 1; i < blocks.Count; i++)
        {
            var b = blocks[i];
            if (b is Heading h)
            {
                if (anchorLevel > 0 && h.Level <= anchorLevel) break;
                if (isAnchor?.Invoke(i) == true) break;
                if (skippingLevel > 0 && h.Level <= skippingLevel) skippingLevel = 0;
                if (IsFootnoteSectionHeading(h.Text))
                {
                    skippingLevel = h.Level;
                    continue;
                }
                continue;
            }
            if (skippingLevel > 0) continue;
            if (IsAlignableBlock(b, absorbed))
                result.Add(b);
        }
        return result;
    }

    private static bool IsAlignableBlock(Block b, IReadOnlySet<int>? absorbed) =>
        b.At >= 0
        && b is Paragraph or Verse or Note
        && (absorbed is null || !absorbed.Contains(b.At));

    private static bool IsFootnoteSectionHeading(string text)
    {
        var t = text.Trim();
        return t is "注释" or "註釋" or "注釋"
            or "课下注释" or "課下註釋" or "課下注釋"
            or "课文注释" or "課文註釋" or "課文注釋"
            or "注解" or "註解" or "词注" or "詞註" or "詞注"
            or "Notes" or "Footnotes";
    }

    private static bool IsChineseLang(string lang) =>
        lang.StartsWith("zh", StringComparison.OrdinalIgnoreCase);

    private static string InferProfile(Book book, string targetLang)
    {
        if (!IsChineseLang(targetLang))
            return ParallelProfiles.EnZh;
        // 扫描原文是否以拉丁字母为主（如英文原著 / 英语教材 + 中文译文）
        var latin = 0;
        var cjk = 0;
        foreach (var v in book.Volumes)
        {
            foreach (var b in v.Blocks)
            {
                if (b is not (Paragraph or Verse)) continue;
                foreach (var r in Library.PlainText(b).EnumerateRunes())
                {
                    if (r.Value is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z')) latin++;
                    else if (r.Value is >= 0x4E00 and <= 0x9FFF) cjk++;
                }
                if (latin + cjk >= 300) break;
            }
            if (latin + cjk >= 300) break;
        }
        if (latin > cjk && latin >= 20)
            return ParallelProfiles.EnZh;
        return book.Era is "现代" or "民国" ? ParallelProfiles.Equal : ParallelProfiles.ClassicalModern;
    }

    [GeneratedRegex(@"^[a-z0-9][a-z0-9_-]*$")]
    private static partial Regex SlugPattern();
}
