using Microsoft.AspNetCore.Html;

namespace Suban;

/// <summary>
/// 扩展块渲染接口：宿主站点（如灯下的交互图解 ArtifactBlock、节选配图 Figure 或文脉自定义块）通过实现此接口
/// 将扩展块或 Figure 渲染到素版正文流中，而无需把业务逻辑写入素版。
/// 独立预览片段（如缘起页）渲染时 <paramref name="reader"/> 可为 null。
/// </summary>
public interface IBlockExtensionRenderer
{
    IHtmlContent Render(Block block, ReaderView? reader);
}

/// <summary>默认空实现：未注册扩展块渲染器时跳过未知的自定义块与宿主图块。</summary>
public sealed class NullBlockExtensionRenderer : IBlockExtensionRenderer
{
    public static readonly NullBlockExtensionRenderer Instance = new();
    public IHtmlContent Render(Block block, ReaderView? reader) => HtmlString.Empty;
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
}
