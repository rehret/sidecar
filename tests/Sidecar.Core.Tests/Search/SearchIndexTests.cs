using Sidecar.Core.Config;
using Sidecar.Core.Search;

namespace Sidecar.Core.Tests.Search;

public sealed class SearchIndexTests : IDisposable
{
    private readonly TempDir dir = new();
    public void Dispose() => dir.Dispose();

    private void Put(string path, string text)
    {
        var full = dir.Combine(["game", .. path.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    private SearchIndex Index()
    {
        Put("game.yaml", "name: Game\npages:\n  - title: Wiki\n    url: https://www.wiki.example/a\n");
        return SearchIndex.Of([new SearchGame(GameLibrary.LoadGame(dir.Combine("game")), "main")]);
    }

    private IReadOnlyList<SearchItem> Find(string query) => Index().Find(query, _ => true, 50);

    [Fact]
    public void A_table_row_is_found_with_its_cells_to_read()
    {
        Put("reference.yaml", "items:\n  - title: Key locations\n    group: Keys\n    file: keys.csv\n");
        Put("reference/keys.csv", "Key,Where,Chance\nLab card,Pockets,6%\nMarsh key,Bunker lockers,4%\n");
        var row = Assert.Single(Find("bunker marsh"));
        Assert.Equal((SearchKind.Table, "Marsh key   Bunker lockers   4%", "keys.csv", 1), (row.Kind, row.Text, row.File, row.At));
        // Words may come from the table's name too, but its name alone means the table.
        Assert.Equal("Lab card   Pockets   6%", Assert.Single(Find("locations lab")).Text);
        Assert.True(Assert.Single(Find("key locations")).IsWhole);
    }

    [Fact]
    public void Notes_lists_pages_and_the_journal_are_searched()
    {
        Put("notes/Tactics.md", "# Start\n\nUse the zebra gun\n");
        Put("lists/goals.yaml", "name: Goals\nentries:\n  - title: Open the vault\n    notes: ask the zebra\n    needs:\n      - Zebra key\n");
        Put("playthroughs/main/journal.yaml", "entries:\n  - date: 2026-12-01\n    happened: Met a zebra\n");
        var found = Find("zebra");
        Assert.Equal([SearchKind.Need, SearchKind.Note, SearchKind.Entry, SearchKind.Journal], found.Select(f => f.Kind));
        Assert.Equal("Open the vault", found[0].Entry);
        Assert.Equal(2, found[1].At);
        Assert.Equal("https://www.wiki.example/a", Assert.Single(Find("wiki")).Url);
    }

    [Fact]
    public void A_group_or_site_alone_finds_its_items_but_a_list_name_only_the_list()
    {
        Put("reference.yaml", "items:\n  - title: Marsh\n    group: Maps\n    url: https://tauceti.example/marsh\n");
        Put("lists/goals.yaml", "name: Goals\nentries:\n  - title: Open the vault\n");
        Assert.Equal("Marsh", Assert.Single(Find("maps")).Text);
        Assert.Equal("Marsh", Assert.Single(Find("tauceti")).Text);
        Assert.Equal(SearchKind.List, Assert.Single(Find("goals")).Kind);
    }

    [Fact]
    public void The_closest_match_comes_first_and_accents_are_optional()
    {
        foreach (var note in new[] { "Overzoë", "The Zoë", "Zoë" }) Put($"notes/{note}.md", "");
        Assert.Equal(["Zoë", "The Zoë", "Overzoë"], Find("zoe").Select(f => f.Text));
    }

    [Fact]
    public void One_long_file_does_not_crowd_out_the_rest()
    {
        Put("notes/Long.md", string.Concat(Enumerable.Repeat("a match\n", 100)));
        Put("notes/Other.md", "one match\n");
        Assert.Equal(7, Find("match").Count);
        Assert.Empty(Find("  "));
    }

    [Fact]
    public void A_broken_file_does_not_stop_the_search()
    {
        Put("reference.yaml", "items: [\n");
        Put("notes/Fine.md", "");
        Assert.Single(Find("fine"));
    }
}
