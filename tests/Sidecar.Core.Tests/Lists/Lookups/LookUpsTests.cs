using Sidecar.Core.Config;
using Sidecar.Core.Lists;
using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Lists.Lookups;
using Sidecar.Core.Lists.Needs;

namespace Sidecar.Core.Tests.Lists.Lookups;

public sealed class LookUpsTests
{
    private const string Wiki = "https://wiki.example/?search={name}&title=Special%3ASearch";
    private static ListLink Link(string url) => new(null, url);

    private static GoalListDefinition List(params (string Title, string? Need, string Url)[] entries) => new("a", "a.yaml", "A", true,
        entries.Select(e => new GoalDefinition(e.Title, e.Need is null ? [Link(e.Url)] : [], "", e.Need is null ? [] : [new Requirement(e.Need, null, false, [Link(e.Url)])])).ToList(), []);

    [Fact]
    public void Three_links_that_differ_only_in_the_name_show_the_form()
    {
        string Url(string name) => Wiki.Replace("{name}", name);
        Assert.Null(LookUps.Detect([List(("x", "Primed Regen", Url("Primed%20Regen")), ("y", "Aim", Url("Aim")))]));
        Assert.Equal(Wiki, LookUps.Detect([List(("x", "Primed Regen", Url("Primed%20Regen")), ("y", "Aim", Url("aim")), ("Ash: fast", null, Url("Ash")), ("z", "Other", "https://b.example/Other"))]));
        // The same name three times shows nothing, and neither does a name that's only some of a word.
        Assert.Null(LookUps.Detect([List(("x", "Aim", Url("Aim")), ("y", "Aim", Url("Aim")), ("z", "Aim", Url("Aim")))]));
        Assert.Null(LookUps.Detect([List(("x", "a", "https://b.example/ba"), ("y", "b", "https://b.example/bb"), ("z", "c", "https://b.example/bc"))]));
    }

    private static LookupConfig Site(string name, string url) => new() { Name = name, Url = url };
    private static LookUps At(params Term[] terms) => new([Site("Wiki", Wiki)], terms);
    private static LookUps AtBoth(params Term[] terms) => new([Site("Wiki", Wiki), Site("Fans", "https://www.fans.example/wiki/{name}")], terms);
    private static string[] Urls(IEnumerable<ListLink> links) => links.Select(l => l.Url).ToArray();

    [Fact]
    public void A_typed_look_up_counts_as_one_and_gives_way_to_a_kept_page()
    {
        var looks = At(new Term("aim", "https://wiki.example/w/Aim"));
        Assert.Equal("Primed Regen", looks.Open(Link(Wiki.Replace("{name}", "Primed%20Regen"))).For);
        Assert.Equal(new OpenedLink(new ListLink("Aim", "https://wiki.example/w/Aim"), "Aim", "Wiki"), looks.Open(Link(Wiki.Replace("{name}", "Aim"))));
        Assert.Null(looks.Open(Link("https://wiki.example/w/Aim")).For);   // written down, so not found by name
        Assert.Equal("Aim", looks.Open(looks.Choose("Aim", [], [])[0]).For);
        Assert.Equal(new OpenedLink(Link("https://b.example/")), looks.Open(Link("https://b.example/")));
        Assert.Null(looks.NameIn("https://wiki.example/?search=&title=Special%3ASearch"));
    }

    [Fact]
    public void A_name_leads_to_every_site_besides_its_own_links()
    {
        var looks = AtBoth(new Term("Aim", "https://wiki.example/w/Aim"));
        var (own, other, typed) = (Link("https://b.example/1"), Link("https://b.example/2"), Link(Wiki.Replace("{name}", "Aim")));
        const string Kept = "https://wiki.example/w/Aim", Fans = "https://www.fans.example/wiki/Aim";
        Assert.Equal([Kept, Fans], Urls(looks.Choose("Aim", [], [])));
        Assert.Equal([own.Url, Kept, Fans], Urls(looks.Choose("Aim", [own], [other])));
        Assert.Equal([other.Url, Kept, Fans], Urls(looks.Choose("Aim", [], [other])));
        Assert.Equal([own.Url, typed.Url, Fans], Urls(looks.Choose("Aim", [typed, own], [])));
        // A link to one of the sites is the link for that site.
        Assert.Equal(["https://fans.example/wiki/Aim_(Mod)", Kept], Urls(looks.Choose("Aim", [Link("https://fans.example/wiki/Aim_(Mod)")], [])));
        Assert.Equal(["Wiki", "Fans"], looks.Choose("Red & Blue", [], []).Select(l => l.Title));
        Assert.Equal("https://wiki.example/?search=Red%20%26%20Blue&title=Special%3ASearch", looks.Choose("Red & Blue", [], [])[0].Url);
        Assert.Empty(new LookUps([], []).Choose("Aim", [], []));
        Assert.Equal([Kept], Urls(new LookUps([], [new Term("Aim", Kept)]).Choose("Aim", [], [])));
    }

    [Fact]
    public void A_page_is_kept_for_one_site_also_when_it_is_somewhere_else()
    {
        var looks = AtBoth(new Term("Aim", "https://fans.example/wiki/Aim_(Mod)"), new Term("Aim", "https://c.example/aim", "Wiki"));
        Assert.Equal(["https://c.example/aim", "https://fans.example/wiki/Aim_(Mod)"], Urls(looks.Choose("Aim", [], [])));
        Assert.Equal("Wiki", looks.Open(looks.Choose("Aim", [], [])[0]).Site);
        Assert.Equal("https://c.example/aim", looks.Kept("aim", "Wiki")!.Url);
        // The site is gone, and its page with it.
        Assert.Equal(["https://wiki.example/?search=Aim&title=Special%3ASearch"], Urls(At(new Term("Aim", "https://c.example/aim", "Old")).Choose("Aim", [], [])));
    }

    [Fact]
    public void A_found_page_keeps_its_own_name_whatever_its_address_looks_like()
    {
        LookUps looks = new([Site("Wiki", "https://w.example/wiki/{name}")], [new("Dante", "https://w.example/p/Frames"), new("Loki", "https://w.example/p/Frames"),
            new("Aim", "https://w.example/wiki/Aim_(Mod)"), new("Dante Build", "https://w.example/wiki/Dante")]);
        foreach (var (name, url) in new[] { ("Loki", "https://w.example/p/Frames"), ("Aim", "https://w.example/wiki/Aim_(Mod)"), ("Dante Build", "https://w.example/wiki/Dante") })
        {
            var opened = looks.Open(looks.Choose(name, [], []).Single());
            Assert.Equal((name, url, "Wiki"), (opened.For, opened.Link.Url, opened.Site));
        }
    }

    [Fact]
    public void A_page_of_a_site_that_is_gone_gives_way_to_one_of_the_site_itself() =>
        Assert.Equal(["https://wiki.example/w/Aim"], Urls(At(new Term("Aim", "https://wiki.example/w/Aim"), new Term("Aim", "https://fans.example/aim"), new Term("Aim", "https://wiki.example/else", "Fans")).Choose("Aim", [], [])));

    [Fact]
    public void Kept_pages_are_read_and_replaced_one_by_one()
    {
        using var dir = new TempDir();
        var file = new TermFile(dir.Path);
        var (wiki, fans) = (new Term("Aim", "https://wiki.example/w/Aim"), new Term("Aim", "https://c.example/aim", "Fans"));
        file.Keep(wiki);
        file.Keep(fans);
        Assert.Equal([wiki, fans], file.Load().Terms);
        file.Keep(wiki with { Url = "https://wiki.example/w/Aim_2" }, wiki);
        Assert.Equal([fans, wiki with { Url = "https://wiki.example/w/Aim_2" }], file.Load().Terms);
        file.Rename("Aim", "Steady");
        Assert.All(file.Load().Terms, t => Assert.Equal("Steady", t.Name));
        Assert.Equal(2, file.Load().Terms.Count);
    }

    [Theory]
    [InlineData("https://a.example/search?q=dark+alloy&page=1", "Dark Alloy", "https://a.example/search?q={name}&page=1")]
    [InlineData("https://a.example/find/dark%20alloy", "dark alloy ", "https://a.example/find/{name}")]
    [InlineData("https://a.example/search?q=aim", "aim", "https://a.example/search?q={name}")]
    [InlineData("https://a.example/items/dark_alloy", "Dark Alloy", "https://a.example/items/{some_name}")]
    [InlineData("https://a.example/en/items/kiteers-ax-5-and-more?tab=1", "Ki'Teer's AX-5 & More", "https://a.example/en/items/{some-name}?tab=1")]
    [InlineData("https://a.example/wiki/Dark_Alloy", "Dark Alloy", "https://a.example/wiki/{Some_Name}")]
    [InlineData("https://a.example/wiki/Dark_Alloy", "dark alloy", "https://a.example/wiki/{Some_Name}")]
    [InlineData("https://a.example/?item=dark_alloy", "Dark Alloy", "https://a.example/?item={some_name}")]
    [InlineData("https://a.example/items/dark_alloy_set", "Dark Alloy", null)]
    [InlineData("https://a.example/search", "aim", null)]
    [InlineData("https://a.example/search", "", null)]
    [InlineData("https://www.light.gg/db/all?f=12(Ice%20Breaker)", "Ice Breaker", "https://www.light.gg/db/all?f=12({name})")]
    [InlineData("https://www.light.gg/db/all?f=12(Ice Breaker)", "Ice Breaker", "https://www.light.gg/db/all?f=12({name})")]
    [InlineData("https://www.light.gg/db/all?f=12(Aim)", "Aim", "https://www.light.gg/db/all?f=12({name})")]
    [InlineData("https://a.example/find?q=%5Bdark%20alloy%5D", "Dark Alloy", "https://a.example/find?q=%5B{name}%5D")]
    [InlineData("https://a.example/find?q=%22dark%20alloy%22&exact=1", "Dark Alloy", "https://a.example/find?q=%22{name}%22&exact=1")]
    [InlineData("https://a.example/wiki/Ash_(Prime_Frame)", "Prime Frame", null)]
    [InlineData("https://a.example/find?q=(dark%20alloy", "Dark Alloy", null)]
    public void A_search_that_was_made_shows_the_form(string url, string text, string? form) => Assert.Equal(form, LookUps.FormOf(url, text).Url);

    [Theory]
    [InlineData("https://a.example/items/aim", "Aim")]
    [InlineData("https://a.example/items/AX-52", "AX-52")]
    public void One_word_in_a_path_does_not_show_how_longer_names_are_written(string url, string text) => Assert.Equal(new AddressForm(null, true), LookUps.FormOf(url, text));

    [Theory]
    [InlineData("{some_name}", "Ki'Teer's AX-52 & Café", "kiteers_ax_52_and_cafe")]
    [InlineData("{some-name}", "Dark  Alloy!", "dark-alloy")]
    [InlineData("{some_name}", "Меч Йоды", "%D0%BC%D0%B5%D1%87_%D0%B9%D0%BE%D0%B4%D1%8B")]
    [InlineData("{some_name}", "다크 합금", "%EB%8B%A4%ED%81%AC_%ED%95%A9%EA%B8%88")]
    [InlineData("{some_name}", "???", "%3F%3F%3F")]
    [InlineData("{Some_Name}", "Ki'Teer of  Old", "Ki%27Teer_of_Old")]
    [InlineData("{Some-Name}", "Dark Alloy", "Dark-Alloy")]
    [InlineData("{name}", "Dark Alloy", "Dark%20Alloy")]
    public void A_site_gets_names_the_way_it_writes_them(string place, string name, string written)
    {
        var looks = new LookUps([new LookupConfig { Name = "Shop", Url = $"https://shop.example/items/{place}" }], []);
        Assert.Equal($"https://shop.example/items/{written}", looks.Choose(name, [], []).Single().Url);
        Assert.Equal((name, "Shop"), looks.AtSites(name).Single().Found);
        Assert.Null(new LookUps([new LookupConfig { Url = "https://shop.example/{some_name}" }], []).NameIn("https://shop.example/dark_alloy"));
    }

    [Theory]
    [InlineData("https://a.example/?q={name}", true)]
    [InlineData("https://a.example/", false)]
    [InlineData("a.example/{name}", false)]
    [InlineData("https://{name}.example/", true)]
    [InlineData("https://a.example/{name}/{name}", false)]
    [InlineData("https://a.example/{some_name}", true)]
    [InlineData("https://a.example/{some-name}/{Some_Name}", false)]
    [InlineData("https://a.example/{other}", false)]
    public void An_address_needs_one_place_for_the_name(string url, bool usable) => Assert.Equal(usable, LookupConfig.IsUsable(url));
}
