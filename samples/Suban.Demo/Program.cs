using System.Text.Encodings.Web;
using System.Text.Unicode;
using Microsoft.AspNetCore.Html;
using Suban;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddRazorPages();
builder.Services.AddSingleton(HtmlEncoder.Create(UnicodeRanges.All));
builder.Services.AddSuban();
builder.Services.AddSingleton<IBlockExtensionRenderer, DemoExtensionRenderer>();
builder.Services.AddSingleton<DemoLibrary>();

var app = builder.Build();
app.MapSubanAssets();
app.MapRazorPages();
app.Run();

public sealed partial class Program;

public sealed record DemoNoteBlock(string Title, string Body) : CustomBlock
{
    public override string? LayerKey => "demo-ext";
    public override string? LayerLabel => "宿主扩展";
    public override string LayerTone => "qing";
}

public sealed class DemoExtensionRenderer : IBlockExtensionRenderer
{
    public IHtmlContent Render(Block block, ReaderView? reader) => block switch
    {
        DemoNoteBlock d => new HtmlString($"<aside class=\"demo-ext\" data-ext=\"1\"><strong>{HtmlEncoder.Default.Encode(d.Title)}</strong><p>{HtmlEncoder.Default.Encode(d.Body)}</p></aside>"),
        Figure f => new HtmlString($"<figure class=\"fig\" data-fig=\"{HtmlEncoder.Default.Encode(f.Kind)}\"></figure>"),
        _ => HtmlString.Empty,
    };
}
