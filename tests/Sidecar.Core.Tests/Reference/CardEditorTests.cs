using Sidecar.Core.Config;
using Sidecar.Core.Lists;
using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Lists.Tracking;
using Sidecar.Core.Notes;
using Sidecar.Core.Reference;

namespace Sidecar.Core.Tests.Reference;

public sealed class CardEditorTests : IDisposable
{
    private sealed class Bin : IRecycleBin
    {
        public void Delete(string path) => File.Delete(path);
        public void DeleteFolder(string path) => Directory.Delete(path, true);
    }

    private const string Index = """
        # mine
        items:
          - title: "Dock: day route"
            url: https://x.example/dock
          - title: Keys
            file: keys.csv
          - title: Night route
            url: https://x.example/night

        """;

    private static readonly DateOnly Today = new(2026, 12, 19);
    private readonly TempDir dir = new();
    private string Game => dir.Combine("games", "one");
    private ReferenceFiles Files => new(Game, new Bin());
    private CardEditor Cards => new(Game, "main", new Bin(), Today);
    private ListEditor Lists => new(Game, "main", new Bin(), Today);
    private ProgressEditor Progress => new(Game, "main", Today);

    public CardEditorTests()
    {
        Write("game.yaml", "name: One\npages:\n  - title: Map\n    url: https://x.example/map\n");
        Write("reference.yaml", Index);
        Write("reference/keys.csv", "a,b\n1,2\n");
    }

    public void Dispose() => dir.Dispose();

    private void Write(string path, string text)
    {
        var full = Path.Combine([Game, .. path.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text.Replace("\r\n", "\n"));
    }

    private string Read(string path) => File.ReadAllText(Path.Combine([Game, .. path.Split('/')]));
    private Dictionary<string, string> All() => Directory.EnumerateFiles(Game, "*", SearchOption.AllDirectories).ToDictionary(p => p, File.ReadAllText);
    private ReferenceItem Card(string name) => Files.Load().Items.Single(i => i.Name == name);
    private Playthrough Load() => new(ListFiles.Lists(Game, "main"), ListFiles.LoadProgress(Game, "main"), Files.Load().Items);
    private Goal FindGoal(GoalListDefinition list, int index) => Load().FindGoal(new GoalId(list.File, list.Goals[index].Title))!;
    private GoalListDefinition List(string file = "goals") => ListFiles.Lists(Game, "main").Single(l => l.File == file);
    private static GoalOrCard Goal(GoalListDefinition list, string title) => new GoalSide(list, title);
    private WebPageCard Page(string name) => Assert.IsType<WebPageCard>(Card(name));

    [Fact]
    public void Starting_a_card_makes_a_goal_that_is_being_worked_on_and_undo_takes_it_all_back()
    {
        var before = All();
        var done = Cards.Start(Card("Dock: day route"), "Dock: day route", "Dock", null, "Goals");
        var entry = Assert.Single(List().Goals);
        Assert.Equal(("dock-day-route", "Dock"), (entry.Card, entry.Lookup));
        Assert.Equal(GoalPlace.Working, FindGoal(List(), 0).Place);
        Assert.Equal("dock-day-route", Card("Dock: day route").Id);
        Assert.StartsWith("# mine\n", Read("reference.yaml"));
        Assert.Throws<ArgumentException>(() => Cards.Start(Card("Dock: day route"), "Again", null, "goals", null));
        Files.Undo(done.Changes);
        Assert.Equal(before.Values, All().Values);
    }

    [Fact]
    public void A_new_address_for_a_card_reaches_the_sidebar_and_its_goal()
    {
        Cards.Start(Card("Night route"), "Night", null, null, "Goals");
        Lists.AddLink(List(), "Night", null, new ListLink("Mine", "https://x.example/night"));
        Lists.AddLink(List(), "Night", null, new ListLink("Else", "https://x.example/else"));
        Cards.Pin(Card("Night route"));
        var before = All();
        var done = Cards.Update(Card("Night route"), "Night route", "Routes", null, " https://x.example/night-2 ");
        Assert.Equal(("https://x.example/night-2", "Routes"), (Page("Night route").Url, Card("Night route").Groups.Single()));
        Assert.Contains("url: https://x.example/night-2", Read("game.yaml"));
        Assert.Equal([new ListLink("Mine", "https://x.example/night-2"), new ListLink("Else", "https://x.example/else")], List().Goals[0].Links);
        Files.Undo(done);
        Assert.Equal(before.Values, All().Values);
        Assert.Throws<ArgumentException>(() => Cards.Update(Card("Night route"), "Night route", null, null, "nowhere"));
        Assert.Equal(before.Values, All().Values);
    }

    [Fact]
    public void An_id_that_is_still_mentioned_is_not_given_to_another_card()
    {
        Write("lists/goals.yaml", "entries:\n  - title: Old\n    card: keys\n");
        Cards.Pin(Card("Keys"));
        Assert.Equal("keys-2", Card("Keys").Id);
        Cards.Pin(Card("Keys"));
        Assert.Equal(["", "keys-2"], GameLibrary.LoadGame(Game).Config!.Pages.Select(p => p.Card ?? ""));
        Assert.Empty(GameLibrary.LoadGame(Game).Problems);   // no address, and that's fine
    }

    [Fact]
    public void Two_cards_with_one_id_are_reported()
    {
        Write("reference.yaml", "items:\n  - title: A\n    url: https://x.example/a\n    id: a\n  - title: B\n    url: https://x.example/b\n    id: A\n");
        Assert.Contains("another item has the id A", Assert.Single(Files.Load().Problems));
    }

    [Fact]
    public void Connecting_moves_what_a_goal_includes_to_the_cards_that_can_hold_it()
    {
        Write("lists/goals.yaml", "entries:\n  - title: All\n    includes: [Night, Plain]\n  - title: Night\n  - title: Plain\n");
        Cards.Connect(Card("Night route"), List(), "Night");
        Assert.Equal(["Night", "Plain"], List().Goals[0].Includes);
        Cards.Connect(Card("Dock: day route"), List(), "All");
        Assert.Equal(["Plain"], List().Goals[0].Includes);
        Assert.Equal(["night-route"], Card("Dock: day route").Includes);
        Assert.Equal(["night-route", "Plain"], FindGoal(List(), 0).Includes.Select(goal => goal.Card?.Id ?? goal.Definition.Title));
    }

    [Fact]
    public void Connecting_a_goal_moves_its_place_in_a_goal_with_a_card_to_the_cards()
    {
        Write("lists/goals.yaml", "entries:\n  - title: All\n    includes: [Night]\n  - title: Night\n");
        Cards.Connect(Card("Dock: day route"), List(), "All");
        Cards.Connect(Card("Night route"), List(), "Night");
        Assert.Empty(List().Goals[0].Includes);
        Assert.Equal(["night-route"], Card("Dock: day route").Includes);
    }

    [Fact]
    public void A_goal_that_links_to_the_new_address_already_keeps_its_old_link()
    {
        Cards.Start(Card("Night route"), "Night", null, null, "Goals");
        Lists.AddLink(List(), "Night", null, new ListLink("Old", "https://x.example/night"));
        Lists.AddLink(List(), "Night", null, new ListLink("New", "https://x.example/night-2"));
        Cards.Update(Card("Night route"), "Night route", null, null, "https://x.example/night-2");
        Assert.Equal([new ListLink("Old", "https://x.example/night"), new ListLink("New", "https://x.example/night-2")], List().Goals[0].Links);
    }

    [Fact]
    public void A_card_saved_with_the_same_address_changes_nothing_else()
    {
        Cards.Pin(Card("Night route"));
        var done = Cards.Update(Card("Night route"), "Night route, renamed", null, null, "https://x.example/night");
        Assert.Equal([Path.Combine(Game, "reference.yaml")], done.Select(change => change.Path));
    }

    [Fact]
    public void Including_a_card_in_one_being_worked_on_starts_the_included_cards_goal()
    {
        Write("lists/a.yaml", "entries:\n  - title: Big\n  - title: Small\n");
        Cards.Connect(Card("Night route"), List("a"), "Big");
        Cards.Connect(Card("Dock: day route"), List("a"), "Small");
        Cards.Start("a", "Big");
        Progress.PutInLater(List("a"), "Small");
        Cards.Include(new CardSide(Card("Night route")), new CardSide(Card("Dock: day route")));
        Assert.Equal("Working Working", Places());
    }

    [Fact]
    public void Deleting_a_card_leaves_its_goal_with_what_it_included_and_undo_brings_it_back()
    {
        Write("lists/goals.yaml", "entries:\n  - title: Day\n  - title: Night\n  - title: Key\n");
        Cards.Connect(Card("Dock: day route"), List(), "Day");
        Cards.Connect(Card("Night route"), List(), "Night");
        Cards.Connect(Card("Keys"), List(), "Key");
        Cards.Include(new CardSide(Card("Dock: day route")), new CardSide(Card("Keys")));
        Cards.Include(new CardSide(Card("Keys")), new CardSide(Card("Night route")));
        Cards.Pin(Card("Keys"));
        var before = All();
        var done = Cards.Delete(Card("Keys"));
        Assert.Null(List().Goals[2].Card);
        Assert.Equal(["Night"], List().Goals[2].Includes);
        Assert.Equal(["Key"], List().Goals[0].Includes);
        Assert.Empty(Card("Dock: day route").Includes);
        Assert.Single(GameLibrary.LoadGame(Game).Config!.Pages);
        Assert.False(File.Exists(Path.Combine(Game, "reference", "keys.csv")));
        Files.Undo(done);
        Assert.Equal(before, All());
    }

    [Fact]
    public void Including_works_across_lists_with_cards_and_refuses_what_it_cant_hold()
    {
        Write("lists/a.yaml", "entries:\n  - title: One\n  - title: Two\n");
        Write("lists/b.yaml", "entries:\n  - title: Three\n");
        Assert.Throws<ArgumentException>(() => Cards.Include(Goal(List("a"), "One"), Goal(List("b"), "Three")));
        Cards.Include(Goal(List("a"), "One"), Goal(List("a"), "Two"));
        var e = Assert.Throws<ArgumentException>(() => Cards.Include(Goal(List("a"), "Two"), Goal(List("a"), "One")));
        Assert.Contains("already", e.Message);
        Cards.Connect(Card("Night route"), List("a"), "One");
        Cards.Connect(Card("Dock: day route"), List("b"), "Three");
        Cards.Include(new GoalSide(List("a"), "One", Card("Night route")), new GoalSide(List("b"), "Three", Card("Dock: day route")));
        Assert.Throws<ArgumentException>(() => Cards.Include(new CardSide(Card("Dock: day route")), new CardSide(Card("Night route"))));
        Assert.Equal(["Three", "Two"], FindGoal(List("a"), 0).GetAllIncludes().Select(goal => goal.Definition.Title));
        Cards.Exclude(new GoalSide(List("a"), "One", Card("Night route")), new GoalSide(List("b"), "Three", Card("Dock: day route")));
        Assert.Empty(Card("Night route").Includes);
    }

    [Fact]
    public void Starting_takes_included_goals_out_of_later()
    {
        Write("lists/a.yaml", "entries:\n  - title: Big\n    includes: [Small, Done]\n  - title: Small\n  - title: Done\n  - title: Rest\n");
        Write("lists/b.yaml", "entries:\n  - title: Elsewhere\n  - title: Quest\n");
        Cards.Connect(Card("Night route"), List("a"), "Big");
        Cards.Connect(Card("Dock: day route"), List("b"), "Elsewhere");
        Cards.Include(new CardSide(Card("Night route")), new CardSide(Card("Dock: day route")));
        Progress.Finish(List("a"), "Done");
        foreach (var (list, title) in new[] { ("a", "Big"), ("a", "Small"), ("a", "Rest"), ("b", "Elsewhere") }) Progress.PutInLater(List(list), title);
        Cards.Start("a", "Big");
        Assert.Equal("Working Working Finished Later | Working Working", Places());
        Cards.Include(Goal(List("a"), "Big"), Goal(List("a"), "Rest"));   // worked on already, so this starts
        Assert.Equal("Working Working Finished Working | Working Working", Places());
    }

    private string Places()
    {
        return string.Join(" | ", Load().Lists.Select(list => string.Join(" ", list.Goals.Select(goal => goal.Place))));
    }

    [Fact]
    public void A_page_from_the_sidebar_becomes_a_card()
    {
        Cards.MoveToReference(GameLibrary.LoadGame(Game).Config!.Pages[0]);
        Assert.Empty(GameLibrary.LoadGame(Game).Config!.Pages);
        Assert.Equal("https://x.example/map", Page("Map").Url);
    }

    [Fact]
    public void Notes_text_and_pictures_are_kept_with_a_card_and_removed_again()
    {
        Files.Set(Card("Keys"), Card("Keys") with { Notes = "Two\r\nlines: here" });
        Files.Set(Page("Night route"), Page("Night route") with { Text = "quoted \"text\"" });
        Assert.Equal(("Two\nlines: here", "quoted \"text\""), (Card("Keys").Notes, Page("Night route").Text));
        Files.SetPicture(Card("Keys"), ".png", [1, 2, 3]);
        Assert.Equal("Keys.png", Card("Keys").Picture);
        Assert.DoesNotContain(Files.Load().Items, i => i.Name == "Keys" && i is FileCard { IsListed: false });
        Files.SetPicture(Card("Keys"), ReferenceItem.NoPicture);
        Assert.False(File.Exists(Path.Combine(Game, "reference", "pictures", "Keys.png")));
        Files.SetPicture(Card("Keys"), null);
        Files.Set(Card("Keys"), Card("Keys") with { Notes = " " });
        Files.Set(Page("Night route"), Page("Night route") with { Text = null });
        Assert.Equal(Index, Read("reference.yaml"));
    }
}
