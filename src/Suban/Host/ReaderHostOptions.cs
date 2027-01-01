using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Html;

namespace Suban;

/// <summary>
/// 扩展块渲染接口：宿主站点（如灯下的交互图解 ArtifactBlock、节选配图 Figure 或文脉自定义块）通过实现此接口
/// 将扩展块、Figure 或覆写的内置块（Case / CommentaryGroup / Illustration）渲染到素版正文流中，而无需把业务逻辑写入素版。
/// 独立预览片段（如缘起页）渲染时 <paramref name="reader"/> 可为 null。
/// </summary>
public interface IBlockExtensionRenderer
{
    IHtmlContent Render(Block block, ReaderView? reader);

    /// <summary>
    /// 声明当前渲染器是否接管指定块。默认接管 <see cref="CustomBlock"/>、<see cref="Figure"/> 及任意非素版内置的扩展 <see cref="Block"/> 子类；
    /// 如需接管内置的 <see cref="Case"/>、<see cref="CommentaryGroup"/> 或 <see cref="Illustration"/>，覆写此方法返回 true 即可。
    /// 返回 false 的扩展块不输出；正文段落、标题等带字位的内置块始终由素版渲染，不会问到这里。
    /// </summary>
    bool CanRender(Block block, ReaderView? reader) =>
        block is not (CommentaryGroup or Illustration or Case) && !BlockViewOverrides.IsSubanOnly(block.GetType());
}

/// <summary>默认空实现：未注册扩展块渲染器时跳过未知的自定义块与宿主图块。</summary>
public sealed class NullBlockExtensionRenderer : IBlockExtensionRenderer
{
    public static readonly NullBlockExtensionRenderer Instance = new();
    public bool CanRender(Block block, ReaderView? reader) => false;
    public IHtmlContent Render(Block block, ReaderView? reader) => HtmlString.Empty;
}

/// <summary>把某类 <see cref="Block"/> 交给宿主自己的 Razor 局部视图渲染，可选将块投影为局部视图期望的模型（如将 <see cref="Figure"/> 投影为 <see cref="Figure.Kind"/>）。</summary>
public sealed record BlockPartialOverride(string ViewName, Func<Block, object>? ModelSelector = null);

/// <summary>
/// 宿主站点块级局部视图覆写映射：允许宿主直接调用 <c>&lt;partial name="Suban/_Blocks" /&gt;</c>，
/// 同时将自定义的 <see cref="CustomBlock"/> / <see cref="Block"/> 子类或需要定制的 <see cref="Case"/>、<see cref="CommentaryGroup"/>、<see cref="Figure"/>、<see cref="Illustration"/>
/// 路由到宿主自己的 Razor 局部视图，避免复制维护整份 <c>_Blocks.cshtml</c>。
/// </summary>
public sealed class BlockViewOverrides
{
    private readonly Dictionary<Type, BlockPartialOverride> _partials = new();

    /// <summary>承载划线字位、栏目带与脚注的内置块，只由素版自己渲染。</summary>
    internal static bool IsSubanOnly(Type type) =>
        type == typeof(Heading) || type == typeof(Paragraph) || type == typeof(Verse) || type == typeof(Note)
        || type == typeof(Gloss) || type == typeof(Stanza) || type == typeof(DramaCue) || type == typeof(DramaLine)
        || type == typeof(Table) || type == typeof(Elision) || type == typeof(Divider);

    /// <exception cref="ArgumentException"><typeparamref name="TBlock"/> 是只由素版渲染的正文块，覆写不会生效。</exception>
    public BlockViewOverrides Map<TBlock>(string viewName, Func<TBlock, object>? modelSelector = null)
        where TBlock : Block
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(viewName);
        if (IsSubanOnly(typeof(TBlock)))
            throw new ArgumentException($"「{typeof(TBlock).Name}」是带字位的正文块，只由素版渲染，不能改用局部视图。");
        _partials[typeof(TBlock)] = new(
            viewName,
            modelSelector is null ? null : block => modelSelector((TBlock)block));
        return this;
    }

    public bool TryResolve(Block block, out string viewName, out object model)
    {
        for (var type = block.GetType(); type is not null && type != typeof(object); type = type.BaseType)
        {
            if (_partials.TryGetValue(type, out var entry))
            {
                viewName = entry.ViewName;
                model = entry.ModelSelector is null ? block : entry.ModelSelector(block);
                return true;
            }
        }
        viewName = "";
        model = block;
        return false;
    }
}

/// <summary>
/// 宿主站点传给素版阅读视图的配置项，取代原先视图对单一站点服务（Ask / Community / Viewer）的直接注入。
/// </summary>
public sealed record ReaderHostOptions
{
    public static readonly ReaderHostOptions Default = new();

    /// <summary>站点名称（如「灯下」「文脉」），用于分享卡与辅助提示。</summary>
    public string SiteName { get; init; } = "素版";

    /// <summary>浏览器本地存储键前缀。灯下保持 "dengxia:" 保证老读者零迁移；文脉可设为 "wenmai:"。</summary>
    public string StoragePrefix { get; init; } = "dengxia:";

    /// <summary>当前页面是否允许选文「问 AI」。</summary>
    public bool EnableAsk { get; init; }

    /// <summary>是否向读者标明 AI 问答由模型后台留痕。</summary>
    public bool EnableArchiveNotice { get; init; }

    /// <summary>是否启用共读热划与公开想法图层。</summary>
    public bool EnableCommunity { get; init; }

    /// <summary>是否在书题旁显示「加入书架」按钮。</summary>
    public bool EnableShelfButton { get; init; } = true;

    /// <summary>公开书目供书摘卡片生成二维码的站内链接；受限书、撤下书与读者书稿应留 null。</summary>
    public string? ShareUrl { get; init; }

    /// <summary>四柱图下面的去处（如命例指到排盘站上的同一造）；返回 null 的那一造不给链接。</summary>
    public Func<Case, (string Href, string Text)?>? CaseLink { get; init; }

    /// <summary>可选封面 SVG 地址，供书摘卡片「本卷」样式使用。</summary>
    public string? CoverUrl { get; init; }

    /// <summary>点击目录顶部的书名或副标时返回的地址；未指定时使用 <see cref="Book.Url"/>。</summary>
    public string? BookHomeUrl { get; init; }

    /// <summary>
    /// 白话这一层在本站的名字（如「导读」）：折叠块的标签、页头的「收起…」「展开…」、批校面板里的层名和由它生成的对照轨都用它。
    /// 留空时标签写「白话释义」，按钮和层名写「白话」。
    /// </summary>
    public string? GlossName { get; init; }

    /// <summary>
    /// 古注这一层在本站的名字（如「注释」），用在同样的几处和注本标签组的读屏名。
    /// 留空时标签和层名写「历代古注」，按钮写「古注」。
    /// </summary>
    public string? CommentaryName { get; init; }

    /// <summary>
    /// 纸面最上面、标题之前的可选插槽（如站点的字标），是 <c>.page-head</c> 的第一个子元素。
    /// 翻页阅读里照样排在第一页；不想显示时由宿主用 <c>html[data-flow="page"]</c> 隐去。
    /// </summary>
    public IHtmlContent? MastheadSlot { get; init; }

    /// <summary>
    /// 页头那一行（书名、对照阅读、展开古注……）末尾的可选插槽（如「问 AI」），排在 <c>&lt;p&gt;</c> 里，只放按钮、链接这类行内元素。
    /// 翻页阅读里是否显示同样由宿主决定。
    /// </summary>
    public IHtmlContent? HeadLineSlot { get; init; }

    /// <summary>文章根元素上可选的上下文标识（如文脉回返文学史/脉络的提示条 HTML）。</summary>
    public IHtmlContent? HeaderSlot { get; init; }

    /// <summary>正文之后、翻页导航之前的可选插槽（如灯下书稿举报、文脉「继续读下一篇」）。</summary>
    public IHtmlContent? FooterSlot { get; init; }

    /// <summary>大卷校记独立接口前缀，默认 "/meta"。</summary>
    public string MetaBaseUrl { get; init; } = "/meta";

    /// <summary>覆盖文章根元素上的 data-book 值（如跨站对读页隔离本机进度与划线）；留空时由 Book.IsWork 自动推导。</summary>
    public string? BookDataId { get; init; }

    /// <summary>页面级块局部视图覆写表，优先级高于通过 <see cref="SubanServiceExtensions.AddSubanBlockViews"/> 注册的全局映射。</summary>
    public BlockViewOverrides? BlockViews { get; init; }

    /// <summary>
    /// 夹注这一层在弹窗里叫什么（如「注释」）。留空时仍写「原书夹注」。
    /// </summary>
    public string? InlineNoteName { get; init; }

    /// <summary>
    /// 注释由哪个模型生成（如「DeepSeek V4.1 Flash」）。与 <see cref="AnnotationVersion"/> 一起以徽章形式显示在弹窗底部。
    /// </summary>
    public string? AnnotationModel { get; init; }

    /// <summary>注释模型的版本（如「1214」或日期）。</summary>
    public string? AnnotationVersion { get; init; }

    /// <summary>
    /// 注释落款的自定义文案或模板。留空时按模型与版本排成结构化徽章，完整说明为「注释由 {model} {version} 生成」；
    /// 填写时支持 <c>{model}</c> 与 <c>{version}</c> 占位，也可以只写固定文字。模型和版本都留空时不落款。
    /// </summary>
    public string? AnnotationCredit { get; init; }

    /// <summary>把两层在本站的名字、注释落款与夹注名写进交给脚本的卷页元数据；都没有设置时原样返回。</summary>
    internal ReaderMeta Rename(ReaderMeta meta)
    {
        var namedLayers = GlossName is not null || CommentaryName is not null;
        var inlineNote = string.IsNullOrWhiteSpace(InlineNoteName) ? null : InlineNoteName.Trim();
        var (credit, model, version) = BuildAnnotationCredit();
        if (!namedLayers && inlineNote is null && credit is null) return meta;
        if (namedLayers)
        {
            meta = meta with
            {
                Layers = [.. meta.Layers.Select(l => l.Key switch
                {
                    "gloss" when GlossName is not null => l with { Label = GlossName },
                    "commentary" when CommentaryName is not null => l with { Label = CommentaryName },
                    _ => l,
                })],
                Parallel = GlossName is null || meta.Parallel is null ? meta.Parallel : meta.Parallel with
                {
                    Tracks = [.. meta.Parallel.Tracks.Select(t => t.FromGloss
                        ? t with { Label = GlossName, Source = ParallelTracks.IsDefaultGlossSource(t.Source) ? "" : t.Source }
                        : t)],
                },
            };
        }
        if (inlineNote is not null) meta = meta with { InlineNoteName = inlineNote };
        if (credit is not null)
        {
            meta = meta with
            {
                AnnotationCredit = credit,
                AnnotationModel = model,
                AnnotationVersion = version,
            };
        }
        return meta;
    }

    private (string? Credit, string? Model, string? Version) BuildAnnotationCredit()
    {
        var model = AnnotationModel?.Trim() ?? "";
        var version = AnnotationVersion?.Trim() ?? "";
        var template = AnnotationCredit?.Trim();
        var isCustom = !string.IsNullOrEmpty(template);
        if (!isCustom)
        {
            if (model.Length == 0 && version.Length == 0) return (null, null, null);
            template = model.Length == 0 ? "注释由版本 {version} 生成"
                : version.Length == 0 ? "注释由 {model} 生成"
                : "注释由 {model} {version} 生成";
        }
        else if (template!.Contains("{model}", StringComparison.Ordinal) || template.Contains("{version}", StringComparison.Ordinal))
        {
            if (model.Length == 0 && version.Length == 0) return (null, null, null);
        }
        var text = template!.Replace("{model}", model, StringComparison.Ordinal).Replace("{version}", version, StringComparison.Ordinal);
        text = Regex.Replace(text, @"\s{2,}", " ").Trim();
        if (text.Length == 0) return (null, null, null);
        return isCustom
            ? (text, null, null)
            : (text, model.Length > 0 ? model : null, version.Length > 0 ? version : null);
    }
}
