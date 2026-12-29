using Sidecar.Core.Config;
using Sidecar.Core.Lists;
using Sidecar.Core.Lists.Lookups;
using Sidecar.Core.Reference;
using Sidecar.Core.Sharing;

namespace Sidecar.Core.Tests.Sharing;

public sealed class GameMergeTests : IDisposable
{
    private readonly SharingGames games = new();
    public void Dispose() => games.Dispose();

    private static readonly byte[] Red = [0x89, 0x50, 0x4E, 0x47, 1];
    private static readonly byte[] Blue = [0x89, 0x50, 0x4E, 0x47, 2];

    private void MyGame(string reference = "", string lists = "")
    {
        SharingGames.Put(Path.Combine(games.MyGame(), "game.yaml"), """
            name: Destiny 2
            process: destiny2.exe
            pages:
              - title: DIM
                url: https://app.destinyitemmanager.com
              - title: Punch card
                card: punch
            lookup:
              - name: light.gg
                url: https://www.light.gg/db/all?f=12({name})
            """);
        if (lists.Length > 0) SharingGames.Put(Path.Combine(games.MyGame(), "lists", "exotics.yaml"), lists);
        if (reference.Length > 0) SharingGames.Put(Path.Combine(games.MyGame(), "reference.yaml"), reference);
    }

    private static string Read(string path) => File.ReadAllText(path);

    [Fact]
    public void Into_a_new_game_everything_comes_with_its_name_and_process()
    {
        MyGame(lists: """
            name: Exotics
            entries:
              - title: Ascendant Punch
            """);
        games.ShareAll();

        var folder = games.OpenAll(into: null);

        var game = (ReadableGame)GameLibrary.LoadGame(games.TheirGame(folder));
        Assert.Equal("destiny-2", folder);
        Assert.Equal("Destiny 2", game.Config.Name);
        Assert.Equal("destiny2.exe", game.Config.Process);
        Assert.Equal(["DIM"], game.Config.Pages.Select(p => p.Title));   // the card page's card didn't come, so it didn't either
        Assert.Equal(["light.gg"], game.Config.Lookup.Select(l => l.Name));
        Assert.Equal(["Ascendant Punch"], ListFiles.LoadList(Path.Combine(games.TheirGame(), "lists", "exotics.yaml"), true).Goals.Select(g => g.Title));
    }

    [Fact]
    public void A_list_both_have_gains_the_entries_needs_and_links_it_lacks_and_keeps_its_own()
    {
        MyGame(lists: """
            name: Exotics
            entries:
              - title: Ascendant Punch
                links:
                  - url: https://guide.example/punch
                needs:
                  - name: Strand
                    links:
                      - url: https://guide.example/strand
              - title: Gjallarhorn
            """);
        games.ShareAll();
        SharingGames.Put(Path.Combine(games.TheirGame(), "game.yaml"), "name: Destiny 2\n");
        SharingGames.Put(Path.Combine(games.TheirGame(), "lists", "exotics.yaml"), """
            name: My exotics
            entries:
              - title: ascendant  punch
                links:
                  - title: mine
                    url: https://mine.example
              - title: Thorn
            """);

        games.OpenAll(into: "destiny-2");

        var list = ListFiles.LoadList(Path.Combine(games.TheirGame(), "lists", "exotics.yaml"), true);
        Assert.Equal("My exotics", list.Name);
        Assert.Equal(["ascendant  punch", "Thorn", "Gjallarhorn"], list.Goals.Select(g => g.Title));
        var punch = list.Goals[0];
        Assert.Equal(["https://mine.example", "https://guide.example/punch"], punch.Links.Select(l => l.Url));
        Assert.Equal("Strand", Assert.Single(punch.Needs).Name);
        Assert.Equal("https://guide.example/strand", Assert.Single(punch.Needs[0].Links).Url);
        Assert.Empty(list.Problems);
    }

    [Fact]
    public void What_the_game_has_already_is_marked_and_a_second_open_adds_nothing()
    {
        MyGame(lists: """
            name: Exotics
            entries:
              - title: Ascendant Punch
            """, reference: """
            items:
              - title: Builds
                url: https://builders.example
            """);
        games.ShareAll();
        var folder = games.OpenAll(into: null);
        var before = Directory.EnumerateFiles(games.TheirGame(folder), "*", SearchOption.AllDirectories).ToDictionary(f => f, Read);

        using var shared = SharedGame.Open(games.File, games.Work);
        var parts = new GameMerge(shared, games.Theirs, folder, _ => false).Parts;
        games.OpenAll(into: folder);

        Assert.All(parts, p => Assert.True(p.IsAlreadyHere, p.Kind.ToString()));
        Assert.Equal(before, Directory.EnumerateFiles(games.TheirGame(folder), "*", SearchOption.AllDirectories).ToDictionary(f => f, Read));
    }

    [Fact]
    public void A_shared_id_taken_by_another_card_gets_a_new_one_and_what_points_at_it_follows()
    {
        MyGame(reference: """
            items:
              - title: Punch guide
                url: https://guide.example/punch
                id: punch
            """, lists: """
            name: Exotics
            entries:
              - title: Ascendant Punch
                card: punch
            """);
        games.ShareAll();
        SharingGames.Put(Path.Combine(games.TheirGame(), "game.yaml"), "name: Destiny 2\n");
        SharingGames.Put(Path.Combine(games.TheirGame(), "reference.yaml"), """
            items:
              - title: Something else
                url: https://other.example
                id: punch
            """);

        games.OpenAll(into: "destiny-2");

        var items = new ReferenceFiles(games.TheirGame(), new SharingGames.Bin()).Load().Items;
        var guide = items.Single(i => i.Title == "Punch guide");
        Assert.Equal("punch-guide", guide.Id);
        Assert.Equal("punch", items.Single(i => i.Title == "Something else").Id);   // theirs keeps its id
        var goal = ListFiles.LoadList(Path.Combine(games.TheirGame(), "lists", "exotics.yaml"), true).Goals.Single();
        Assert.Equal("punch-guide", goal.Card);
        var page = ((ReadableGame)GameLibrary.LoadGame(games.TheirGame())).Config.Pages.Single(p => p.Title == "Punch card");
        Assert.Equal("punch-guide", page.Card);
    }

    [Fact]
    public void A_card_already_here_under_another_id_takes_the_shared_pointers()
    {
        MyGame(reference: """
            items:
              - title: Punch guide
                url: https://guide.example/punch
                id: punch
            """, lists: """
            name: Exotics
            entries:
              - title: Ascendant Punch
                card: punch
            """);
        games.ShareAll();
        SharingGames.Put(Path.Combine(games.TheirGame(), "game.yaml"), "name: Destiny 2\n");
        SharingGames.Put(Path.Combine(games.TheirGame(), "reference.yaml"), """
            items:
              - title: Punch guide
                url: https://guide.example/punch
            """);

        games.OpenAll(into: "destiny-2");

        var item = Assert.Single(new ReferenceFiles(games.TheirGame(), new SharingGames.Bin()).Load().Items);
        Assert.NotNull(item.Id);
        Assert.Equal(item.Id, ListFiles.LoadList(Path.Combine(games.TheirGame(), "lists", "exotics.yaml"), true).Goals.Single().Card);
    }

    [Fact]
    public void A_ticked_page_whose_card_wasnt_ticked_is_said_to_be_left_out()
    {
        MyGame(reference: """
            items:
              - title: Punch guide
                url: https://guide.example/punch
                id: punch
            """);
        games.ShareAll();
        using var shared = SharedGame.Open(games.File, games.Work);
        var merge = new GameMerge(shared, games.Theirs, null, _ => false);

        var folder = merge.Apply(merge.Parts.Where(p => p.Kind == SharePartKind.Pages).SelectMany(p => p.Items).ToList(), new DateOnly(2027, 1, 2));

        Assert.Equal(["DIM"], ((ReadableGame)GameLibrary.LoadGame(games.TheirGame(folder))).Config.Pages.Select(p => p.Title));
        Assert.Equal(["Left out the page Punch card: it shows a reference card that wasn't ticked."], merge.Skipped);
    }

    [Fact]
    public void A_card_left_out_of_the_share_is_taken_off_the_entries_that_pointed_at_it()
    {
        MyGame(reference: """
            items:
              - title: Punch guide
                url: https://guide.example/punch
                id: punch
            """, lists: """
            name: Exotics
            entries:
              - title: Ascendant Punch
                card: punch
            """);
        var share = GameShare.Read(games.MyGame(), []);
        share.Write(games.File, share.Parts.Where(p => p.Kind != SharePartKind.Reference).SelectMany(p => p.Items).ToList());
        SharingGames.Put(Path.Combine(games.TheirGame(), "game.yaml"), "name: Destiny 2\n");
        SharingGames.Put(Path.Combine(games.TheirGame(), "reference.yaml"), """
            items:
              - title: Not the punch guide
                url: https://other.example
                id: punch
            """);

        games.OpenAll(into: "destiny-2");

        Assert.Null(ListFiles.LoadList(Path.Combine(games.TheirGame(), "lists", "exotics.yaml"), true).Goals.Single().Card);
    }

    [Fact]
    public void A_note_whose_name_is_taken_comes_in_as_shared_and_its_pasted_picture_is_renamed_where_another_has_the_name()
    {
        MyGame();
        SharingGames.Put(Path.Combine(games.MyGame(), "notes", "Raid.md"), "Mine: ![](pictures/2026-12-28-1.png)");
        SharingGames.Put(Path.Combine(games.MyGame(), "notes", "pictures", "2026-12-28-1.png"), Red);
        games.ShareAll();
        SharingGames.Put(Path.Combine(games.TheirGame(), "game.yaml"), "name: Destiny 2\n");
        SharingGames.Put(Path.Combine(games.TheirGame(), "notes", "Raid.md"), "Theirs: ![](pictures/2026-12-28-1.png)");
        SharingGames.Put(Path.Combine(games.TheirGame(), "notes", "pictures", "2026-12-28-1.png"), Blue);

        games.OpenAll(into: "destiny-2");

        var notes = Path.Combine(games.TheirGame(), "notes");
        Assert.Equal("Theirs: ![](pictures/2026-12-28-1.png)", Read(Path.Combine(notes, "Raid.md")));
        Assert.Equal("Mine: ![](pictures/2026-12-28-1-2.png)", Read(Path.Combine(notes, "Raid (shared).md")));
        Assert.Equal(Blue, File.ReadAllBytes(Path.Combine(notes, "pictures", "2026-12-28-1.png")));
        Assert.Equal(Red, File.ReadAllBytes(Path.Combine(notes, "pictures", "2026-12-28-1-2.png")));
    }

    [Fact]
    public void A_term_follows_its_look_up_site_to_the_name_the_game_gives_that_address()
    {
        MyGame();
        new TermFile(games.MyGame()).Keep(new Term("Gjallarhorn", "https://www.light.gg/db/items/1", "light.gg"));
        games.ShareAll();
        SharingGames.Put(Path.Combine(games.TheirGame(), "game.yaml"), """
            name: Destiny 2
            lookup:
              - name: Light GG
                url: https://www.light.gg/db/all?f=12({name})
            """);

        games.OpenAll(into: "destiny-2");

        Assert.Equal(new Term("Gjallarhorn", "https://www.light.gg/db/items/1", "Light GG"), Assert.Single(new TermFile(games.TheirGame()).Load().Terms));
        Assert.Equal(["Light GG"], ((ReadableGame)GameLibrary.LoadGame(games.TheirGame())).Config.Lookup.Select(l => l.Name));
    }

    [Fact]
    public void Extensions_the_person_has_are_marked_already_here()
    {
        MyGame();
        games.ShareAll(extensions: [new SharedExtension("aaaabbbbccccddddeeeeffffgggghhhh", "Reader"), new SharedExtension("ppppoooonnnnmmmmllllkkkkjjjjiiii", "Blocker")]);

        using var shared = SharedGame.Open(games.File, games.Work);
        var part = new GameMerge(shared, games.Theirs, null, id => id.StartsWith('a')).Parts.Single(p => p.Kind == SharePartKind.Extensions);

        Assert.Equal([("Reader", true), ("Blocker", false)], part.Items.Select(i => (i.Label, i.IsAlreadyHere)));
    }
}
