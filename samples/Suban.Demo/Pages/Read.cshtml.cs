using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Suban;

public sealed class ReadModel(DemoLibrary demo) : PageModel
{
    public ReaderView ViewModel { get; private set; } = null!;
    public ReaderHostOptions HostOptions { get; private set; } = ReaderHostOptions.Default;

    public IActionResult OnGet(string book, string volume)
    {
        var lang = Script.Of(Request);
        if (demo.Find(book, lang) is not { } b) return NotFound();
        if (ReaderView.OfVolume(b, volume) is not { } view) return NotFound();
        ViewModel = view with
        {
            FullUrl = $"/read/{b.Id}/{volume}",
            Toc = [.. view.Toc.Select((t, i) => t with { Url = $"/read/{b.Id}/{b.Volumes[i].Slug}" })],
        };
        HostOptions = new ReaderHostOptions
        {
            SiteName = "素版演示",
            BookHomeUrl = "/",
            EnableShelfButton = false,
            HeaderSlot = new HtmlString($"<p class=\"demo-profile\">文体档位：{b.EffectiveProfile}</p>"),
        };
        return Page();
    }
}
