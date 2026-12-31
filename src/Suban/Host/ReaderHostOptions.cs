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
}
