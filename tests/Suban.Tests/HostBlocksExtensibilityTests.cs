using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Suban;
using Xunit;

namespace Suban.Tests;

public sealed class HostBlocksExtensibilityTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private sealed record DirectHostBlock(string Label, string Icon) : Block;

    private sealed class FullOverrideRenderer : IBlockExtensionRenderer
    {
        public bool CanRender(Block block, ReaderView? reader) =>
            block is Case or CommentaryGroup or Illustration or CustomBlock or Figure or DirectHostBlock;

        public IHtmlContent Render(Block block, ReaderView? reader) => block switch
        {
            Case => new HtmlString("<div data-custom-case=\"renderer\">case-ext</div>"),
            CommentaryGroup => new HtmlString("<div data-custom-cm=\"renderer\">cm-ext</div>"),
            Illustration il => new HtmlString($"<div data-custom-il=\"renderer\">{il.Alt}</div>"),
            Figure f => new HtmlString($"<div data-custom-fig=\"renderer\">{f.Kind}</div>"),
            DirectHostBlock b => new HtmlString($"<div data-direct-block=\"renderer\">{b.Label}</div>"),
            CustomBlock => new HtmlString("<div data-custom-block=\"renderer\">cb-ext</div>"),
            _ => HtmlString.Empty,
        };
    }

    [Fact]
    public void TextbookBandIsPublicForHostViews()
    {
        var type = typeof(TextbookBand);
        Assert.True(type.IsPublic);
        Assert.NotNull(type.GetConstructor([typeof(IReadOnlyList<Block>)]));
        Assert.NotNull(type.GetProperty(nameof(TextbookBand.Kind))?.GetMethod);
        Assert.True(type.GetMethod(nameof(TextbookBand.Open))?.IsPublic);
        Assert.True(type.GetMethod(nameof(TextbookBand.EndsBefore))?.IsPublic);
        Assert.True(type.GetMethod(nameof(TextbookBand.Pass))?.IsPublic);
        Assert.True(type.GetMethod(nameof(TextbookBand.Paragraph))?.IsPublic);
        Assert.True(type.GetMethod(nameof(TextbookBand.Close))?.IsPublic);
    }

    [Fact]
    public void BlockViewOverridesResolvesExactBaseTypeAndProjection()
    {
        var overrides = new BlockViewOverrides()
            .Map<CustomBlock>("_HostCustom")
            .Map<Figure>("_HostFigure", static f => f.Kind)
            .Map<DirectHostBlock>("_HostArtifact");

        Assert.True(overrides.TryResolve(new DemoNoteBlock("t", "b"), out var cbView, out var cbModel));
        Assert.Equal("_HostCustom", cbView);
        Assert.IsType<DemoNoteBlock>(cbModel);

        Assert.True(overrides.TryResolve(new Figure("nayin"), out var figView, out var figModel));
        Assert.Equal("_HostFigure", figView);
        Assert.Equal("nayin", figModel);

        Assert.True(overrides.TryResolve(new DirectHostBlock("图谱", "toc"), out var directView, out var directModel));
        Assert.Equal("_HostArtifact", directView);
        Assert.IsType<DirectHostBlock>(directModel);

        Assert.False(overrides.TryResolve(new Paragraph("普通段落"), out _, out _));
    }

    [Fact]
    public void AddSubanBlockViewsAccumulatesRegistrationsAcrossCalls()
    {
        var services = new ServiceCollection();
        services.AddSubanBlockViews(v => v.Map<Case>("_Case"));
        services.AddSubanBlockViews(v => v.Map<Figure>("_Figure", static f => f.Kind));

        using var sp = services.BuildServiceProvider();
        var overrides = sp.GetRequiredService<BlockViewOverrides>();
        Assert.True(overrides.TryResolve(new Case(["甲子", "乙丑", "丙寅", "丁卯"], ["戊辰"]), out var caseView, out _));
        Assert.Equal("_Case", caseView);
        Assert.True(overrides.TryResolve(new Figure("chart"), out var figView, out var figModel));
        Assert.Equal("_Figure", figView);
        Assert.Equal("chart", figModel);
    }

    [Fact]
    public void ExtensionRendererDefaultCanRenderMatchesOnlyExtensionAndUnknownBlocks()
    {
        IBlockExtensionRenderer basic = new DemoExtensionRenderer();
        Assert.True(basic.CanRender(new DemoNoteBlock("t", "b"), null));
        Assert.True(basic.CanRender(new Figure("chart"), null));
        Assert.True(basic.CanRender(new DirectHostBlock("a", "toc"), null));
        Assert.False(basic.CanRender(new Case(["甲子", "乙丑", "丙寅", "丁卯"], ["戊辰"]), null));
        Assert.False(basic.CanRender(new CommentaryGroup("g1", []), null));
        Assert.False(basic.CanRender(new Paragraph("正文"), null));

        Assert.False(NullBlockExtensionRenderer.Instance.CanRender(new DirectHostBlock("a", "toc"), null));
    }

    [Fact]
    public void BlockViewOverridesRejectsBlocksOnlySubanRenders()
    {
        var overrides = new BlockViewOverrides();
        Assert.Throws<ArgumentException>(() => overrides.Map<Paragraph>("_P"));
        Assert.Throws<ArgumentException>(() => overrides.Map<Table>("_T"));
        overrides.Map<Case>("_C").Map<CommentaryGroup>("_G").Map<Illustration>("_I").Map<Figure>("_F").Map<Block>("_Any");
    }

    private sealed class DecliningRenderer : IBlockExtensionRenderer
    {
        public bool CanRender(Block block, ReaderView? reader) => block is DirectHostBlock;
        public IHtmlContent Render(Block block, ReaderView? reader) => new HtmlString($"<i data-ext=\"{block.GetType().Name}\"></i>");
    }

    [Fact]
    public async Task BlocksTheRendererDeclinesAreNotSentToIt()
    {
        using var declining = factory.WithWebHostBuilder(b =>
            b.ConfigureServices(s => s.Replace(ServiceDescriptor.Singleton<IBlockExtensionRenderer, DecliningRenderer>())));
        var html = await RenderBlocksAsync(declining.Services,
            [new Figure("toc"), new DemoNoteBlock("扩展", "内容"), new DirectHostBlock("图", "ask")]);
        Assert.Contains("data-ext=\"DirectHostBlock\"", html);
        Assert.DoesNotContain("data-ext=\"Figure\"", html);
        Assert.DoesNotContain("data-ext=\"DemoNoteBlock\"", html);
    }

    [Fact]
    public async Task BlocksPartialRendersHostPartialOverridesAndRendererHooksEndToEnd()
    {
        var blocks = new Block[]
        {
            new Paragraph("正文段落。") { At = 0 },
            new Case(["甲子", "乙丑", "丙寅", "丁卯"], ["戊辰", "己巳"]) { At = 6 },
            new CommentaryGroup("g1", [new CommentaryEdition("ed1", "清·示例注者", "刻本", Script.Hans, "底本", "公版", [new CommentaryItem("注文")])]),
            new Figure("toc"),
            new Illustration("/img/a.webp", "示例图"),
            new DemoNoteBlock("扩展", "内容"),
            new DirectHostBlock("自定义交互块", "ask"),
        };

        // 1. 通过 IBlockExtensionRenderer.CanRender 接管内置块与直接继承 Block 的宿主块
        using var rendererFactory = factory.WithWebHostBuilder(b =>
            b.ConfigureServices(s => s.Replace(ServiceDescriptor.Singleton<IBlockExtensionRenderer, FullOverrideRenderer>())));
        var rendererHtml = await RenderBlocksAsync(rendererFactory.Services, blocks);
        Assert.Contains("data-custom-case=\"renderer\"", rendererHtml);
        Assert.Contains("data-custom-cm=\"renderer\"", rendererHtml);
        Assert.Contains("data-custom-il=\"renderer\"", rendererHtml);
        Assert.Contains("data-custom-fig=\"renderer\"", rendererHtml);
        Assert.Contains("data-custom-block=\"renderer\"", rendererHtml);
        Assert.Contains("data-direct-block=\"renderer\"", rendererHtml);
        Assert.Contains("自定义交互块", rendererHtml);

        // 2. 通过全局 AddSubanBlockViews 与页面级 ReaderHostOptions.BlockViews 路由到宿主局部视图（含模型投影）
        using var partialFactory = factory.WithWebHostBuilder(b =>
            b.ConfigureServices(s =>
            {
                s.RemoveAll<IBlockExtensionRenderer>(); // 即使未注册 IBlockExtensionRenderer 也能无报错渲染
                s.AddSubanBlockViews(v => v
                    .Map<Figure>("Suban/_Icon", static f => f.Kind)
                    .Map<DirectHostBlock>("Suban/_Icon", static d => d.Icon));
            }));

        var pageHost = ReaderHostOptions.Default with
        {
            BlockViews = new BlockViewOverrides().Map<Case>("Suban/_Icon", static _ => "shut"),
        };
        var partialHtml = await RenderBlocksAsync(partialFactory.Services, blocks, pageHost);
        Assert.Contains("href=\"#i-shut\"", partialHtml); // 页面级 Case 覆写生效
        Assert.Contains("href=\"#i-toc\"", partialHtml);  // 全局 Figure -> Figure.Kind 投影局部视图生效
        Assert.Contains("href=\"#i-ask\"", partialHtml);  // 全局 DirectHostBlock 局部视图生效
        Assert.Contains("class=\"commentaries\"", partialHtml); // 未覆写的 CommentaryGroup 回退素版默认视图
        Assert.Contains("class=\"suban-figure\"", partialHtml); // 未覆写的 Illustration 回退素版默认视图
    }

    internal static async Task<string> RenderBlocksAsync(IServiceProvider rootServices, IReadOnlyList<Block> blocks, ReaderHostOptions? host = null, ReaderView? reader = null)
    {
        using var scope = rootServices.CreateScope();
        var sp = scope.ServiceProvider;
        var viewEngine = sp.GetRequiredService<IRazorViewEngine>();
        var tempData = sp.GetRequiredService<ITempDataProvider>();
        var httpContext = new DefaultHttpContext { RequestServices = sp };
        var actionContext = new ActionContext(httpContext, new RouteData(), new ActionDescriptor());

        var viewResult = viewEngine.FindView(actionContext, "Suban/_Blocks", isMainPage: false);
        Assert.True(viewResult.Success, $"找不到视图 Suban/_Blocks：{string.Join(", ", viewResult.SearchedLocations)}");

        var viewData = new ViewDataDictionary<IReadOnlyList<Block>>(new EmptyModelMetadataProvider(), new ModelStateDictionary())
        {
            Model = blocks,
        };
        if (host is not null) viewData["ReaderHost"] = host;
        if (reader is not null) viewData["ReaderView"] = reader;

        await using var writer = new StringWriter();
        var viewContext = new ViewContext(actionContext, viewResult.View, viewData, new TempDataDictionary(httpContext, tempData), writer, new HtmlHelperOptions());
        await viewResult.View.RenderAsync(viewContext);
        return writer.ToString();
    }
}
