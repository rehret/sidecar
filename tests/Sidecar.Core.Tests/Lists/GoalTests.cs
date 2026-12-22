using Sidecar.Core.IO;
using Sidecar.Core.Lists;
using Sidecar.Core.Notes;

namespace Sidecar.Core.Tests.Lists;

/// <summary>Parts, nice to haves, what's being worked on, and goals that include others.</summary>
public sealed class GoalTests : IDisposable
{
    private sealed class Bin : IRecycleBin
    {
        public void Delete(string path) => File.Delete(path);
        public void DeleteFolder(string path) => Directory.Delete(path, true);
    }

    private const string Ships = """
        name: Ships
        entries:
          - title: Scout
            needs:
              - name: Blueprint
                part: true
                usedUp: true
              - Pilot
          - title: Hauler
            needs:
              - name: Blueprint
                part: true
                usedUp: true
              - name: Paint
                nice: true
                usedUp: true
              - name: Steel
                amount: 3
                usedUp: true
          - title: Fleet
            includes: [Scout, Hauler]
            needs:
              - name: Steel
                amount: 2
                usedUp: true
              - Pilot

        """;

    private readonly TempDir dir = new();
    private static readonly DateOnly Day1 = new(2026, 12, 1);

    public GoalTests() => Write("lists/ships.yaml", Ships);
    public void Dispose() => dir.Dispose();

    private void Write(string path, string text)
    {
        var full = dir.Combine(path.Split('/'));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text.Replace("\r\n", "\n"));
    }

    private string Read(string path) => File.ReadAllText(dir.Combine(path.Split('/')));
    private ListEditor Editor(string playthrough = "main") => new(dir.Path, playthrough, new Bin(), Day1);
    private Tracker Track(string playthrough = "main") => new(ListFiles.Lists(dir.Path, playthrough), ListFiles.LoadProgress(dir.Path, playthrough));
    private GoalListDefinition List => ListFiles.Lists(dir.Path, "main").Single();
    private static GoalDefinition Entry(Tracker track, string title) => track.Lists.SelectMany(l => l.Entries).Single(e => e.Title == title);
    private static string Show(IEnumerable<ItemShortfall> needs) => string.Join(", ", needs.Select(n => $"{n.Name} {n.Have}/{n.Total}"));
    private static string Show(Tracker track, string title) => string.Join(", ", track.Requirements.GetTotals(track.Includes.GetNode(track.Lists[0], Entry(track, title))).Select(n => $"{n.Item.Label} {n.Have}/{n.Total}"));
    private string Places() { var t = Track(); return string.Join(" ", t.Lists[0].Entries.Select(e => t.Status.GetPlace(t.Lists[0], e))); }
    private static ItemKey Part(string goal, string name = "Blueprint") => new(name, "ships", goal);

    [Fact]
    public void A_goal_moves_to_another_list_as_written_with_where_it_stands()
    {
        Write("lists/a.yaml", "name: A\nentries:\n  # why\n  - title: Bow\n    needs:\n      - name: Grip\n        part: true\n  - title: Other\n");
        Write("lists/b.yaml", "name: B\nentries:\n  - title: There\n");
        GoalListDefinition A() => ListFiles.Lists(dir.Path, "main").Single(l => l.File == "a");
        GoalListDefinition B() => ListFiles.Lists(dir.Path, "main").Single(l => l.File == "b");
        Editor().PutInLater(A(), "Bow");
        Editor().SetHave(new ItemKey("Grip", "a", "Bow"), 1);
        Editor().MoveEntryTo(A(), "Bow", B());
        Assert.Equal("name: B\nentries:\n  - title: There\n  # why\n  - title: Bow\n    needs:\n      - name: Grip\n        part: true\n", Read("lists/b.yaml"));
        var track = Track();
        Assert.Equal(1, track.Requirements.GetAmountHeld(new ItemKey("Grip", "b", "Bow")));
        Assert.Equal(0, track.Requirements.GetAmountHeld(new ItemKey("Grip", "a", "Bow")));
        Assert.Equal(GoalPlace.Later, track.Status.GetPlace(B(), B().Entries[1]));     // its place goes along
        Assert.Equal(GoalPlace.Working, track.Status.GetPlace(B(), B().Entries[0]));
        // Finished stays finished.
        Editor().Finish(B(), "Bow");
        Editor().MoveEntryTo(B(), "Bow", A());
        Assert.True(Track().Status.IsFinished(A(), A().Entries[1]));
        var before = (Read("lists/a.yaml"), Read("lists/b.yaml"), Read("playthroughs/main/progress.yaml"));
        Write("lists/b.yaml", "name: B\nentries:\n  - title: bow\n");
        Assert.Throws<ArgumentException>(() => Editor().MoveEntryTo(A(), "Bow", B()));
        Assert.Throws<ArgumentException>(() => Editor().MoveEntryTo(ListFiles.Lists(dir.Path, "main").Single(l => l.File == "ships"), "Scout", A()));   // Fleet includes it
        Assert.Equal((before.Item1, before.Item3), (Read("lists/a.yaml"), Read("playthroughs/main/progress.yaml")));
        Assert.Equal(Ships.Replace("\r\n", "\n"), Read("lists/ships.yaml"));
    }

    [Fact]
    public void A_goal_does_not_move_where_another_playthrough_would_lose_it()
    {
        Write("lists/a.yaml", "name: A\nentries:\n  - title: Bow\n");
        Write("playthroughs/second/progress.yaml", "name: Second\n");
        Write("playthroughs/main/lists/own.yaml", "name: Own\nentries:\n  - title: Mine\n");
        GoalListDefinition Of(string file) => ListFiles.Lists(dir.Path, "main").Single(l => l.File == file);
        Assert.Throws<ArgumentException>(() => Editor().MoveEntryTo(Of("a"), "Bow", Of("own")));
        Editor().MoveEntryTo(Of("own"), "Mine", Of("a"));
        Assert.Equal(["Bow", "Mine"], Of("a").Entries.Select(e => e.Title));
        Assert.Empty(Of("own").Entries);
    }

    [Fact]
    public void A_part_counts_for_its_goal_alone()
    {
        Editor().SetHave(Part("Scout"), 1);
        Editor().SetHave("Pilot", 1);
        var track = Track();
        Assert.Equal("Scout: Blueprint 1/1, Pilot 1/1, Hauler: Blueprint 0/1, Steel 0/5", Show(track.Requirements.GetShortfalls()));
        Assert.True(track.Requirements.IsReady(Entry(track, "Scout")));
        Assert.Equal(0, track.Requirements.GetAmountHeld("Blueprint"));
        Assert.Null(track.Requirements.IsConsumed("Blueprint"));
        Assert.Empty(track.Audit.FindUnneededHeld());
    }

    [Fact]
    public void Ticking_one_part_keeps_the_other_goals_part()
    {
        foreach (var goal in new[] { "Scout", "Hauler" }) Editor().SetHave(Part(goal), 1);
        Editor().SetHave("Blueprint", 2);
        Editor().SetHave(Part("Scout"), 0);
        Assert.Equal((0, 1, 2), (Track().Requirements.GetAmountHeld(Part("Scout")), Track().Requirements.GetAmountHeld(Part("Hauler")), Track().Requirements.GetAmountHeld("Blueprint")));
    }

    [Fact]
    public void Finishing_spends_required_parts_and_unticking_needs_them_again()
    {
        Editor().SetHave(Part("Hauler"), 1);
        Editor().SetHave("Steel", 4);
        Editor().SetHave("Paint", 1);
        var finished = Editor().Finish(List, "Hauler");
        Assert.Equal((0, 1, 1), (Track().Requirements.GetAmountHeld(Part("Hauler")), Track().Requirements.GetAmountHeld("Steel"), Track().Requirements.GetAmountHeld("Paint")));
        var track = Track();
        Assert.True(track.Requirements.IsMet(track.Lists[0], Entry(track, "Hauler"), track.Requirements.GetRequired(Entry(track, "Hauler"))[0]));
        Editor().SetState(List, "Hauler", false);
        Assert.Equal(0, Track().Requirements.GetAmountHeld(Part("Hauler")));
        Editor().Finish(List, "Hauler");
        Editor().Undo(finished with { Spent = [(Part("Hauler"), 1, Day1)] });
        Assert.Equal(1, Track().Requirements.GetAmountHeld(Part("Hauler")));
    }

    [Fact]
    public void Nice_to_have_holds_nothing_back_and_stays_until_it_is_spent_on_the_finished_goal()
    {
        Editor().SetHave(Part("Hauler"), 1);
        Editor().SetHave("Steel", 3);
        var track = Track();
        Assert.True(track.Requirements.IsReady(Entry(track, "Hauler")));
        Assert.Equal("Paint 0/1", Show(track.Requirements.GetOptionalShortfalls()));
        Editor().Finish(List, "Hauler");
        var paint = Assert.Single(Track().Requirements.GetOptionalShortfalls());
        Editor().Spend(paint, 1);
        Assert.Empty(Track().Requirements.GetOptionalShortfalls());
        Assert.Equal(0, Track().Requirements.GetAmountHeld("Paint"));
        Assert.Contains("spent:", Read("playthroughs/main/progress.yaml"));
        Editor().SetState(List, "Hauler", false);
        Assert.DoesNotContain("spent:", Read("playthroughs/main/progress.yaml"));
        Assert.Equal("Paint 0/1", Show(Track().Requirements.GetOptionalShortfalls()));
    }

    [Fact]
    public void Something_required_elsewhere_is_listed_once_as_needed()
    {
        Editor().AddNeed(List, "Scout", "Paint", null, false);
        Assert.Empty(Track().Requirements.GetOptionalShortfalls());
        Assert.Contains("Paint 0/1", Show(Track().Requirements.GetShortfalls()));
        Editor().SetHave("Paint", 1);
        Editor().Finish(List, "Hauler");
        Assert.Empty(Track().Requirements.GetOptionalShortfalls());          // Scout comes first
        Editor().Finish(List, "Scout");              // and spends it
        Assert.Equal("Paint 0/1", Show(Track().Requirements.GetOptionalShortfalls()));
    }

    [Fact]
    public void A_bigger_goal_counts_what_it_includes_once_per_name_and_per_part()
    {
        Editor().SetHave("Steel", 4);
        var track = Track();
        Assert.Equal("Steel 4/5, Pilot 0/1, Scout: Blueprint 0/1, Hauler: Blueprint 0/1", Show(track, "Fleet"));
        Assert.Equal("Steel 4/5, Pilot 0/1, Scout: Blueprint 0/1, Hauler: Blueprint 0/1", Show(track.Requirements.GetShortfalls(new GoalId("ships", "Fleet"))));
        Assert.Equal(0.2, track.Requirements.GetCompletion(Entry(track, "Fleet"))!.Value, 3);
        // What a finished one used up counts as had.
        Editor().Finish(List, "Hauler");
        Assert.Equal("Steel 4/5, Pilot 0/1, Scout: Blueprint 0/1, Hauler: Blueprint 1/1", Show(Track(), "Fleet"));
        // It's ready once it has its own and what it includes is finished.
        Editor().SetHave("Steel", 2);
        Editor().SetHave("Pilot", 1);
        track = Track();
        Assert.False(track.Requirements.IsReady(Entry(track, "Fleet")));
        Editor().Finish(List, "Scout");
        Editor().SetHave("Steel", 2);
        track = Track();
        Assert.True(track.Requirements.IsReady(Entry(track, "Fleet")));
    }

    [Fact]
    public void Loops_are_refused_and_one_written_by_hand_ends()
    {
        var track = Track();
        GoalNode Node(string title) => track.Includes.GetNode(track.Lists[0], Entry(track, title));
        Assert.False(track.Includes.CanInclude(Node("Scout"), Node("Fleet")));
        Assert.False(track.Includes.CanInclude(Node("Scout"), Node("Scout")));
        Assert.True(track.Includes.CanInclude(Node("Scout"), Node("Hauler")));
        Editor().Include(List, "Scout", "Fleet");
        track = Track();
        Assert.Equal(["Scout", "Hauler"], track.Includes.GetAllIncludes(Node("Fleet")).Select(n => n.Entry!.Title));
        Assert.Equal(["Fleet", "Hauler"], track.Includes.GetAllIncludes(Node("Scout")).Select(n => n.Entry!.Title));
    }

    [Fact]
    public void Cards_hold_what_is_included_across_lists()
    {
        Write("lists/a.yaml", "entries:\n  - title: Big\n    card: big\n    needs: [One]\n");
        Write("lists/b.yaml", "entries:\n  - title: Small\n    card: small\n    needs: [Two]\n  - title: Copy\n    card: SMALL\n");
        var track = new Tracker(ListFiles.Lists(dir.Path, "main"), ListFiles.LoadProgress(dir.Path, "main"), new Dictionary<string, IReadOnlyList<string>> { ["big"] = ["small", "bare", "gone"], ["small"] = [], ["bare"] = ["small"] });
        Assert.Equal(["small", "bare"], track.Includes.GetDirectIncludes(track.Includes.GetCardNode("big")).Select(n => n.Card));
        Assert.Equal(["One", "Two"], track.Requirements.GetTotals(track.Includes.GetCardNode("big")).Select(n => n.Item.Name));
        Assert.Equal(["big", "bare"], track.Includes.GetIncludedBy(track.Includes.GetCardNode("small")).Select(n => n.Card));
        Assert.Equal(["Small", "Copy"], Assert.Single(track.Audit.FindSharedCards()).Goals.Select(g => g.Definition.Title));
    }

    [Fact]
    public void A_card_without_a_goal_counts_what_it_includes_even_in_later()
    {
        Write("lists/b.yaml", "entries:\n  - title: Small\n    card: small\n    needs: [Two]\n");
        Write("playthroughs/main/progress.yaml", "entries:\n  - list: b\n    title: Small\n    place: later\n");
        var track = new Tracker(ListFiles.Lists(dir.Path, "main"), ListFiles.LoadProgress(dir.Path, "main"), new Dictionary<string, IReadOnlyList<string>> { ["bare"] = ["small"], ["small"] = [] });
        Assert.Equal(["Two"], track.Requirements.GetTotals(track.Includes.GetCardNode("bare")).Select(n => n.Item.Name));
    }

    [Fact]
    public void Every_goal_is_worked_on_until_it_is_put_in_later()
    {
        Assert.Equal("Working Working Working", Places());
        Assert.False(File.Exists(Path.Combine(dir.Path, "playthroughs", "main", "progress.yaml")) && Read("playthroughs/main/progress.yaml").Contains("working"));
        Editor().PutInLater(List, "Fleet");
        Assert.Equal("Working Working Later", Places());
        Assert.Equal("Scout: Blueprint 0/1, Pilot 0/1, Hauler: Blueprint 0/1, Steel 0/3", Show(Track().Requirements.GetShortfalls()));
        var before = Read("playthroughs/main/progress.yaml");
        var started = Editor().Start([(List, "Fleet")]);
        Assert.Equal("Working Working Working", Places());
        Assert.Contains("title: Fleet\n    place: working\n", Read("playthroughs/main/progress.yaml"));   // always written out
        GameFiles.Undo(dir.Path, started.Changes);
        Assert.Equal(before, Read("playthroughs/main/progress.yaml"));
    }

    [Fact]
    public void A_finished_goal_that_is_unticked_is_worked_on()
    {
        Editor().PutInLater(List, "Hauler");
        Editor().PutInLater(List, "Fleet");
        Editor().Finish(List, "Scout");
        Editor().Finish(List, "Hauler");
        Assert.Equal("Finished Finished Later", Places());
        Editor().SetState(List, "Scout", false);
        Editor().SetState(List, "Hauler", false);
        Assert.Equal("Working Working Later", Places());   // even one that was in Later before
    }

    [Fact]
    public void A_goal_for_later_is_left_out_of_a_total_unless_the_bigger_one_is_too()
    {
        Editor().PutInLater(List, "Hauler");
        Assert.Equal("Steel 0/2, Pilot 0/1, Scout: Blueprint 0/1", Show(Track(), "Fleet"));
        Editor().PutInLater(List, "Fleet");
        Assert.Equal("Steel 0/5, Pilot 0/1, Scout: Blueprint 0/1, Hauler: Blueprint 0/1", Show(Track(), "Fleet"));
    }

    [Fact]
    public void Deleting_a_goal_takes_it_out_of_what_includes_it_and_drops_its_parts()
    {
        Editor().SetHave(Part("Scout"), 1);
        Editor().RemoveEntry(List, "Scout");
        Assert.Equal(["Hauler"], List.Entries[1].Includes);
        Assert.Empty(Track().Audit.FindUnneededHeld());
    }

    [Fact]
    public void Renaming_a_goal_takes_its_parts_and_mentions_along_in_every_playthrough()
    {
        var second = Editor().CreatePlaythrough("Second", copyOwn: false);
        foreach (var user in new[] { "main", second }) Editor(user).SetHave(Part("Scout"), 1);
        Editor().RenameEntry(List, "Scout", "Ranger");
        Assert.Equal(["Ranger", "Hauler"], List.Entries[2].Includes);
        Assert.Equal((1, 1, 0), (Track().Requirements.GetAmountHeld(Part("Ranger")), Track(second).Requirements.GetAmountHeld(Part("Ranger")), Track().Requirements.GetAmountHeld(Part("Scout"))));
    }

    [Fact]
    public void A_need_becomes_a_part_with_its_tick_only_when_nothing_else_needs_the_name()
    {
        Editor().AddNeed(List, "Scout", "Engine", null, true);
        Editor().SetHave("Engine", 1);
        Editor().SetHave("Pilot", 1);
        Editor().SetPart(List, "Scout", "Engine", true);
        Editor().SetPart(List, "Scout", "Pilot", true);
        Assert.Equal((1, 0, 0, 1), (Track().Requirements.GetAmountHeld(Part("Scout", "Engine")), Track().Requirements.GetAmountHeld("Engine"), Track().Requirements.GetAmountHeld(Part("Scout", "Pilot")), Track().Requirements.GetAmountHeld("Pilot")));
        Assert.True(List.Entries[0].Needs.Single(n => n.Name == "Engine") is { GoalSpecific: true, Consumed: true });
        Editor().SetPart(List, "Scout", "Engine", false);
        Assert.Equal((0, 1), (Track().Requirements.GetAmountHeld(Part("Scout", "Engine")), Track().Requirements.GetAmountHeld("Engine")));
    }

    [Fact]
    public void A_need_changes_all_at_once_or_not_at_all()
    {
        var second = Editor().CreatePlaythrough("Second", copyOwn: false);
        Editor().AddNeed(List, "Scout", "Engine", null, false);
        Editor().AddNeed(List, "Fleet", "Engine", null, false);
        foreach (var user in new[] { "main", second }) Editor(user).SetHave("Engine", 1);
        Requirement Of(string goal, string name) => Entry(Track(), goal).Needs.Single(n => n.Name == name);
        void Change(string goal, RequirementChange was, RequirementChange to) => Editor().ChangeNeed(List, goal, was, to, everywhere: true);
        RequirementChange engine = new("Engine", null, false, false, false), motor = new("Motor", 3, true, true, true), drive = new("Drive", null, false, false, false);

        // For this goal alone, the others keep theirs.
        Change("Scout", engine, motor);
        Assert.True(Of("Scout", "Motor") is { Amount: 3, Consumed: true, GoalSpecific: true, Optional: true });
        Assert.True(Of("Fleet", "Engine") is { Amount: null, Consumed: false, GoalSpecific: false, Optional: false });
        // What's had of a part goes along when it gets another name and is shared from then on.
        foreach (var user in new[] { "main", second }) Editor(user).SetHave(Part("Scout", "Motor"), 2);
        Change("Scout", motor, drive);
        Assert.True(Of("Scout", "Drive") is { Amount: null, Consumed: false, GoalSpecific: false, Optional: false });
        Assert.Equal((2, 2), (Track().Requirements.GetAmountHeld("Drive"), Track(second).Requirements.GetAmountHeld("Drive")));
        Change("Fleet", engine, new("Core", 2, true, false, false));
        Assert.True(Of("Fleet", "Core") is { Amount: 2, Consumed: true });

        // It's made a part, and only then turns out to have a name that's taken.
        string[] files = ["lists/ships.yaml", "playthroughs/main/progress.yaml", $"playthroughs/{second}/progress.yaml"];
        var before = files.Select(Read).ToList();
        Assert.Throws<ArgumentException>(() => Change("Scout", drive, drive with { Name = "Pilot", GoalSpecific = true }));
        Assert.Equal(before, files.Select(Read));
    }

    [Fact]
    public void A_part_is_left_out_of_what_goes_by_name()
    {
        Editor().AddNeed(List, "Fleet", "Blueprint", null, false);
        Editor().SetHave(Part("Scout"), 1);
        Editor().RenameNeed("Blueprint", "Fleet plan");
        Editor().SetUsedUp("Fleet plan", true);
        Assert.Equal(["Blueprint", "Blueprint", "Fleet plan"], List.Entries.Select(e => e.Needs.Single(n => n.Name.Contains("lan") || n.Name == "Blueprint").Name));
        Editor().RenameNeedHere(List, "Scout", "Blueprint", "Schematic");
        Assert.Equal(1, Track().Requirements.GetAmountHeld(Part("Scout", "Schematic")));
        Editor().RemoveNeed(List, "Scout", "Schematic");
        Assert.Empty(Track().Audit.FindUnneededHeld());
    }

    [Fact]
    public void A_need_moves_to_another_goal_with_its_links_and_what_is_had_of_it()
    {
        Editor().AddLink(List, "Scout", "Blueprint", new ListLink("Where", "https://x.example/b"));
        Editor().SetHave(Part("Scout"), 1);
        Editor().MoveNeedTo(List, "Scout", "Blueprint", "Fleet");
        Assert.Equal("https://x.example/b", Assert.Single(List.Entries[2].Needs.Single(n => n.GoalSpecific).Links).Url);
        Assert.Equal((0, 1), (Track().Requirements.GetAmountHeld(Part("Scout")), Track().Requirements.GetAmountHeld(Part("Fleet"))));
        Assert.Throws<ArgumentException>(() => Editor().MoveNeedTo(List, "Scout", "Pilot", "Fleet"));
    }

    [Fact]
    public void Renaming_a_need_reaches_its_kept_page_and_what_was_spent()
    {
        var terms = new TermFile(dir.Path);
        terms.Keep(new Term("Paint", "https://x.example/paint"));
        Editor().Finish(List, "Hauler");
        Editor().Spend(Track().Requirements.GetOptionalShortfalls().Single(), 1);
        Editor().RenameNeed("Paint", "Red paint");
        Assert.Equal(new Term("Red paint", "https://x.example/paint"), Assert.Single(terms.Load().Terms));
        Assert.Empty(Track().Requirements.GetOptionalShortfalls());
    }

    [Fact]
    public void Grouping_refuses_goals_with_a_card_or_others_inside()
    {
        Write("lists/ships.yaml", "entries:\n  - title: A\n    card: a\n  - title: B\n    includes: [C]\n  - title: C\n  - title: D\n");
        Assert.Throws<ArgumentException>(() => Editor().Group(List, ["A"], "D"));
        Assert.Throws<ArgumentException>(() => Editor().Group(List, ["B"], "D"));
        Editor().Group(List, ["C"], "D");
        Assert.Empty(List.Entries[1].Includes);
    }

    [Fact]
    public void Files_from_before_this_stay_as_they_are_until_something_changes()
    {
        const string progress = "# mine\nhave:\n  - Steel\nentries:\n  - list: ships\n    title: Scout\n    place: finished   # yay\n";
        Write("playthroughs/main/progress.yaml", progress);
        Editor().SetHave("Pilot", 1);
        Assert.StartsWith(progress.Replace("  - Steel\n", "  - Steel\n  - name: Pilot\n    date: 2026-12-01\n"), Read("playthroughs/main/progress.yaml"));
        Assert.Equal("Finished Working Working", Places());
    }

    [Fact]
    public void A_change_that_fails_halfway_puts_everything_back()
    {
        var before = Read("lists/ships.yaml");
        Assert.Throws<ArgumentException>(() => GameFiles.Change(dir.Path, () =>
        {
            Editor().SetHave("Steel", 1);
            Editor().Include(List, "Scout", "Hauler");
            throw new ArgumentException("no");
        }));
        Assert.Equal(before, Read("lists/ships.yaml"));
        Assert.False(File.Exists(dir.Combine("playthroughs", "main", "progress.yaml")));
    }
}
