using Sidecar.Core.Config;
using Sidecar.Core.Lists;

namespace Sidecar.Core.Tests.Lists;

public sealed class LookUpsTests
{
    private const string Wiki = "https://wiki.example/?search={name}&title=Special%3ASearch";
    private static ListLink Link(string url) => new(null, url);

    private static GameList List(params (string Title, string? Need, string Url)[] entries) => new("a", "a.yaml", "A", true, [],
        entries.Select(e => new ListEntry(e.Title, e.Need is null ? [Link(e.Url)] : [], "", e.Need is null ? [] : [new Need(e.Need, null, false, [Link(e.Url)])])).ToList(), []);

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

    [Fact]
    public void A_typed_look_up_counts_as_one_and_gives_way_to_a_kept_page()
    {
        var looks = new LookUps(Wiki, [new Term("aim", "https://wiki.example/w/Aim")]);
        var typed = Link(Wiki.Replace("{name}", "Primed%20Regen"));
        Assert.Equal("Primed Regen", looks.Open(typed).Ask);
        Assert.Equal(new OpenedLink(new ListLink("Aim", "https://wiki.example/w/Aim"), KeptFor: "aim"), looks.Open(Link(Wiki.Replace("{name}", "Aim"))));
        Assert.Equal("aim", looks.Open(Link("https://wiki.example/w/Aim")).KeptFor);
        Assert.Equal(new OpenedLink(Link("https://b.example/")), looks.Open(Link("https://b.example/")));
        Assert.Null(looks.NameIn("https://wiki.example/?search=&title=Special%3ASearch"));
    }

    [Fact]
    public void Its_own_link_comes_first_then_anothers_then_the_kept_page_then_the_look_up()
    {
        var looks = new LookUps(Wiki, [new Term("Aim", "https://wiki.example/w/Aim")]);
        var (own, other, typed) = (Link("https://b.example/1"), Link("https://b.example/2"), Link(Wiki.Replace("{name}", "Aim")));
        Assert.Equal([own], looks.Choose("Aim", [typed, own], [other]));
        Assert.Equal([other], looks.Choose("Aim", [typed], [other]));
        Assert.Equal([typed], looks.Choose("Aim", [typed], []));
        Assert.Equal("https://wiki.example/w/Aim", looks.Choose("Aim", [], []).Single().Url);
        Assert.Equal("https://wiki.example/?search=Red%20%26%20Blue&title=Special%3ASearch", looks.Choose("Red & Blue", [], []).Single().Url);
        Assert.Empty(new LookUps(null, []).Choose("Aim", [], []));
        Assert.Equal("Red & Blue", looks.NameIn(looks.For("Red & Blue")!.Url));
    }

    [Theory]
    [InlineData("https://a.example/?q={name}", true)]
    [InlineData("https://a.example/", false)]
    [InlineData("a.example/{name}", false)]
    [InlineData("https://{name}.example/", true)]
    [InlineData("https://a.example/{name}/{name}", false)]
    public void An_address_needs_one_place_for_the_name(string url, bool usable) => Assert.Equal(usable, LookupConfig.IsUsable(url));
}
