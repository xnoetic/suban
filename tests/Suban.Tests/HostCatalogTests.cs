using Microsoft.AspNetCore.Mvc.Testing;
using Suban;
using Xunit;

namespace Suban.Tests;

/// <summary>宿主自管书目时要用到的几处：正文链接、四柱图的去处，热刷新时没变的接着用。</summary>
public sealed class HostCatalogTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly ScriptTables Tables = ScriptTables.Load("後后 雲云 書书", "后後 云雲 书書");

    private static Book Entry(string id, string title) => new(id, "诸子", title, "佚名", "", "", "")
    {
        Era = "战国",
        Original = Script.Hans,
        Cover = Covers.ForWork(id, title, "song"),
    };

    private static readonly Dictionary<string, string> Texts = new()
    {
        ["one/full.md"] = "# 上卷\n\n甲子之后，乙丑继之。\n\n云在青天。",
        ["two/full.md"] = "# 下卷\n\n书读百遍，其义自见。",
        ["one/variants.tsv"] = "卷\t前文\t底本\t對校本\t後文\t判斷\n上卷\t甲子之\t后\t後來\t，乙丑\t異文\n",
    };

    private static readonly Book[] Shelf = [Entry("one", "第一书"), Entry("two", "第二书")];

    private static IEnumerable<InlineLink> Point(Book book, Volume volume) =>
        book.Id != "one" ? [] : volume.Blocks.OfType<Paragraph>().Where(p => p.Text.StartsWith("甲子", StringComparison.Ordinal))
            .Select(p => new InlineLink(p.At, 0, 2, "https://example.com/甲子?a=1&b=2", "去看<甲子>", "干支"));

    private static IReadOnlyDictionary<string, AnnotationIndex> Annotate(IReadOnlyDictionary<string, Library> libraries, IReadOnlyDictionary<string, string> texts) =>
        AnnotationIndex.Build(libraries, texts, [], libraries.ToDictionary(l => l.Key, l => new Finder(l.Value, Tables)), Tables, Point);

    [Theory]
    [InlineData(Script.Hans)]
    [InlineData(Script.Hant)]
    public void HostLinksRenderWithoutMovingAnyCharacter(string lang)
    {
        // 没有校记也没有互引的一卷，只有链接也要出得来。
        var texts = Texts.Where(t => !t.Key.EndsWith(".tsv", StringComparison.Ordinal)).ToDictionary();
        var libraries = Library.Load(Shelf, texts, Tables);
        var book = libraries[lang].Find("one")!;
        var view = ReaderView.OfVolume(book, book.Volumes[0].Slug, Annotate(libraries, texts)[lang])!;

        var layer = Assert.Single(view.Meta.Layers, l => l.Key == "link");
        Assert.Equal(("干支", "zi", 1), (layer.Label, layer.Tone, layer.Count));

        var paragraph = view.Blocks.OfType<Paragraph>().First();
        var seq = 0;
        var html = InlineHtmlRenderer.Render(paragraph.Text, view.PageAnnotations.SpansByBlockAt[paragraph.At], System.Text.Encodings.Web.HtmlEncoder.Default, ref seq);
        Assert.Contains("<a class=\"text-link\" href=\"https://example.com/", html);
        Assert.DoesNotContain("<甲子>", html);
        Assert.Equal(paragraph.Text, System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(html, "<[^>]+>", "")));

        Assert.Empty(ReaderView.OfVolume(libraries[lang].Find("two")!, libraries[lang].Find("two")!.Volumes[0].Slug, Annotate(libraries, texts)[lang])!.Meta.Layers);
    }

    [Fact]
    public async Task CaseChartLinksOnlyWhereTheHostSaysSo()
    {
        var held = new Case(["甲子", "乙丑", "丙寅", "丁卯"], ["戊辰"]);
        var bare = await RenderCase(held, null);
        var linked = await RenderCase(held, new ReaderHostOptions { CaseLink = c => ("https://example.com/c/" + string.Concat(c.Pillars), "去研读") });
        var declined = await RenderCase(held, new ReaderHostOptions { CaseLink = _ => null });

        Assert.DoesNotContain("class=\"further\"", bare);
        Assert.DoesNotContain("class=\"further\"", declined);
        Assert.Matches("<p class=\"further\"><a href=\"https://example.com/c/[^\"]+\">[^<]+</a></p>\\s*</figure>", linked);
    }

    private Task<string> RenderCase(Case model, ReaderHostOptions? host) =>
        HostBlocksExtensibilityTests.RenderBlocksAsync(factory.Services, [model], host);

    [Fact]
    public void ScriptTablesKeepIdentityAndNameWhatChanged()
    {
        Assert.Same(Tables, ScriptTables.Load("後后 雲云 書书", "后後 云雲 书書", Tables));

        var next = ScriptTables.Load("後后 雲云 書书", "后後 云雲 书書 干乾", Tables);
        Assert.NotSame(Tables, next);
        var words = next.Unlike(Tables);
        Assert.True("天干地支".AsSpan().ContainsAny(words));
        Assert.False("云在青天".AsSpan().ContainsAny(words));

        // 一个字没换的，还给原来那一串，简繁共用。
        var same = new string("天地玄黄".ToCharArray());
        Assert.Same(same, Tables.Convert(same, Script.Hant));
        Assert.Equal("雲在", Tables.Convert("云在", Script.Hant));
    }

    [Fact]
    public void RefreshRereadsOnlyWhatTheHostDoesNotKeep()
    {
        var first = Library.Load(Shelf, Texts, Tables);
        var finder = new Finder(first[Script.Hans], Tables);
        Assert.Equal(0, finder.Ready);
        Assert.NotEmpty(finder.Find("甲子之后乙丑继之", null));
        Assert.Equal(2, finder.Ready);

        // 第二部改了一篇，第一部交回原来的两套；它的底本已经不在手边也不碍事。
        var changed = new Dictionary<string, string> { ["two/full.md"] = "# 下卷\n\n书读千遍，其义自见。" };
        var kept = new Dictionary<string, (Book, Book)> { ["one"] = (first[Script.Hans].Find("one")!, first[Script.Hant].Find("one")!) };
        var second = Library.Load(Shelf, changed, Tables, inParallel: true, kept: kept);
        foreach (var lang in new[] { Script.Hans, Script.Hant })
        {
            Assert.Same(first[lang].Find("one"), second[lang].Find("one"));
            Assert.NotSame(first[lang].Find("two"), second[lang].Find("two"));
            Assert.Equal(["one", "two"], second[lang].Books.Select(b => b.Id));
        }

        var next = new Finder(second[Script.Hans], Tables, finder);
        Assert.Equal(1, next.Ready);
        Assert.NotEmpty(next.Find("书读千遍其义自见", null));
        Assert.Empty(next.Find("书读百遍其义自见", null));

        // 换了「书」字的简繁，第一部里没有这个字，照旧接着用；第二部要重算。
        var glyphs = ScriptTables.Load("後后 雲云", "后後 云雲", Tables);
        Assert.Equal(1, new Finder(second[Script.Hans], glyphs, next).Ready);
    }

    [Fact]
    public void PackedVariantsAreReusedOnlyForKeptBooks()
    {
        var libraries = Library.Load(Shelf, Texts, Tables);
        var before = Annotate(libraries, Texts)[Script.Hans];
        var slug = libraries[Script.Hans].Find("one")!.Volumes[0].Slug;
        Assert.Equal("後來", Tables.Convert(Assert.Single(before.ForVolume("one", slug).Variants).Compare, Script.Hant));

        var edited = new Dictionary<string, string>(Texts) { ["one/variants.tsv"] = Texts["one/variants.tsv"].Replace("後來", "以後") };
        string Compare(Func<string, bool> kept) =>
            Tables.Convert(Assert.Single(AnnotationIndex.Build(libraries, [], libraries.ToDictionary(l => l.Key, l => new Finder(l.Value, Tables)), Tables,
                AnnotationIndex.PackVariants(edited, before, kept))[Script.Hans].ForVolume("one", slug).Variants).Compare, Script.Hant);
        Assert.Equal("以後", Compare(_ => false));
        Assert.Equal("後來", Compare(id => id == "one"));
    }

    [Fact]
    public void VolumeTextIsRebuiltIdenticallyAfterItIsReleased()
    {
        var volume = Library.Load(Shelf, Texts, Tables)[Script.Hans].Find("one")!.Volumes[0];
        var (plain, count) = (string.Concat(volume.Plain), volume.Runes.Length);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.Equal(plain, volume.Plain);
        Assert.Equal(count, volume.Runes.Length);
        Assert.Equal(TextFormat.WholeBook, "全书");
    }
}
