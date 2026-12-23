using Sidecar.Core.IO;
using Sidecar.Core.Lists;
using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Lists.Lookups;
using Sidecar.Core.Lists.Needs;
using Sidecar.Core.Lists.Tracking;
using Sidecar.Core.Notes;
using Sidecar.Core.Reference;

namespace Sidecar.Core.Tests.Lists.Goals;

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
    private ProgressEditor Progress(string playthrough = "main") => new(dir.Path, playthrough, Day1);
    private PlaythroughEditor Playthroughs => new(dir.Path, new Bin());
    private Playthrough Load(string playthrough = "main") => new(ListFiles.Lists(dir.Path, playthrough), ListFiles.LoadProgress(dir.Path, playthrough));
    private ProgressAudit Audit() => new(Load());
    private GoalListDefinition List => ListFiles.Lists(dir.Path, "main").Single();
    private static Goal FindGoal(Playthrough playthrough, string title) => playthrough.Goals.Single(goal => goal.Definition.Title == title);
    private static Goal FindGoal(Playthrough playthrough, GoalListDefinition list, int index) => playthrough.FindGoal(new GoalId(list.File, list.Goals[index].Title))!;
    private static string Show(IEnumerable<ItemShortfall> needs) => string.Join(", ", needs.Select(n => $"{n.Name} {n.Have}/{n.Total}"));
    private static string Show(Playthrough playthrough, string title) => string.Join(", ", FindGoal(playthrough, title).GetTotals().Select(n => $"{n.Item.Label} {n.Have}/{n.Total}"));
    private string Places() => string.Join(" ", Load().Lists[0].Goals.Select(goal => goal.Place));
    private static ItemKey Part(string goal, string name = "Blueprint") => new(name, "ships", goal);

    [Fact]
    public void A_goal_moves_to_another_list_as_written_with_where_it_stands()
    {
        Write("lists/a.yaml", "name: A\nentries:\n  # why\n  - title: Bow\n    needs:\n      - name: Grip\n        part: true\n  - title: Other\n");
        Write("lists/b.yaml", "name: B\nentries:\n  - title: There\n");
        GoalListDefinition A() => ListFiles.Lists(dir.Path, "main").Single(l => l.File == "a");
        GoalListDefinition B() => ListFiles.Lists(dir.Path, "main").Single(l => l.File == "b");
        Progress().PutInLater(A(), "Bow");
        Progress().SetHave(new ItemKey("Grip", "a", "Bow"), 1);
        Editor().MoveGoalTo(A(), "Bow", B());
        Assert.Equal("name: B\nentries:\n  - title: There\n  # why\n  - title: Bow\n    needs:\n      - name: Grip\n        part: true\n", Read("lists/b.yaml"));
        var track = Load();
        Assert.Equal(1, track.GetAmountHeld(new ItemKey("Grip", "b", "Bow")));
        Assert.Equal(0, track.GetAmountHeld(new ItemKey("Grip", "a", "Bow")));
        Assert.Equal(GoalPlace.Later, FindGoal(track, B(), 1).Place);     // its place goes along
        Assert.Equal(GoalPlace.Working, FindGoal(track, B(), 0).Place);
        // Finished stays finished.
        Progress().Finish(B(), "Bow");
        Editor().MoveGoalTo(B(), "Bow", A());
        Assert.True(FindGoal(Load(), A(), 1).IsFinished);
        var before = (Read("lists/a.yaml"), Read("lists/b.yaml"), Read("playthroughs/main/progress.yaml"));
        Write("lists/b.yaml", "name: B\nentries:\n  - title: bow\n");
        Assert.Throws<ArgumentException>(() => Editor().MoveGoalTo(A(), "Bow", B()));
        Assert.Throws<ArgumentException>(() => Editor().MoveGoalTo(ListFiles.Lists(dir.Path, "main").Single(l => l.File == "ships"), "Scout", A()));   // Fleet includes it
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
        Assert.Throws<ArgumentException>(() => Editor().MoveGoalTo(Of("a"), "Bow", Of("own")));
        Editor().MoveGoalTo(Of("own"), "Mine", Of("a"));
        Assert.Equal(["Bow", "Mine"], Of("a").Goals.Select(e => e.Title));
        Assert.Empty(Of("own").Goals);
    }

    [Fact]
    public void A_part_counts_for_its_goal_alone()
    {
        Progress().SetHave(Part("Scout"), 1);
        Progress().SetHave("Pilot", 1);
        var track = Load();
        Assert.Equal("Scout: Blueprint 1/1, Pilot 1/1, Hauler: Blueprint 0/1, Steel 0/5", Show(track.GetShortfalls()));
        Assert.True(FindGoal(track, "Scout").IsReady());
        Assert.Equal(0, track.GetAmountHeld("Blueprint"));
        Assert.Null(track.IsConsumed("Blueprint"));
        Assert.Empty(new ProgressAudit(track).FindUnneededHeld());
    }

    [Fact]
    public void Ticking_one_part_keeps_the_other_goals_part()
    {
        foreach (var goal in new[] { "Scout", "Hauler" }) Progress().SetHave(Part(goal), 1);
        Progress().SetHave("Blueprint", 2);
        Progress().SetHave(Part("Scout"), 0);
        Assert.Equal((0, 1, 2), (Load().GetAmountHeld(Part("Scout")), Load().GetAmountHeld(Part("Hauler")), Load().GetAmountHeld("Blueprint")));
    }

    [Fact]
    public void Finishing_spends_required_parts_and_unticking_needs_them_again()
    {
        Progress().SetHave(Part("Hauler"), 1);
        Progress().SetHave("Steel", 4);
        Progress().SetHave("Paint", 1);
        var finished = Progress().Finish(List, "Hauler");
        Assert.Equal((0, 1, 1), (Load().GetAmountHeld(Part("Hauler")), Load().GetAmountHeld("Steel"), Load().GetAmountHeld("Paint")));
        var track = Load();
        Assert.True(FindGoal(track, "Hauler").IsMet(FindGoal(track, "Hauler").RequiredItems[0]));
        Progress().SetState(List, "Hauler", false);
        Assert.Equal(0, Load().GetAmountHeld(Part("Hauler")));
        Progress().Finish(List, "Hauler");
        Progress().Undo(finished with { Spent = [(Part("Hauler"), 1, Day1)] });
        Assert.Equal(1, Load().GetAmountHeld(Part("Hauler")));
    }

    [Fact]
    public void Nice_to_have_holds_nothing_back_and_stays_until_it_is_spent_on_the_finished_goal()
    {
        Progress().SetHave(Part("Hauler"), 1);
        Progress().SetHave("Steel", 3);
        var track = Load();
        Assert.True(FindGoal(track, "Hauler").IsReady());
        Assert.Equal("Paint 0/1", Show(track.GetOptionalShortfalls()));
        Progress().Finish(List, "Hauler");
        var paint = Assert.Single(Load().GetOptionalShortfalls());
        Progress().Spend(paint, 1);
        Assert.Empty(Load().GetOptionalShortfalls());
        Assert.Equal(0, Load().GetAmountHeld("Paint"));
        Assert.Contains("spent:", Read("playthroughs/main/progress.yaml"));
        Progress().SetState(List, "Hauler", false);
        Assert.DoesNotContain("spent:", Read("playthroughs/main/progress.yaml"));
        Assert.Equal("Paint 0/1", Show(Load().GetOptionalShortfalls()));
    }

    [Fact]
    public void Something_required_elsewhere_is_listed_once_as_needed()
    {
        Editor().AddNeed(List, "Scout", "Paint", null, false);
        Assert.Empty(Load().GetOptionalShortfalls());
        Assert.Contains("Paint 0/1", Show(Load().GetShortfalls()));
        Progress().SetHave("Paint", 1);
        Progress().Finish(List, "Hauler");
        Assert.Empty(Load().GetOptionalShortfalls());          // Scout comes first
        Progress().Finish(List, "Scout");              // and spends it
        Assert.Equal("Paint 0/1", Show(Load().GetOptionalShortfalls()));
    }

    [Fact]
    public void A_bigger_goal_counts_what_it_includes_once_per_name_and_per_part()
    {
        Progress().SetHave("Steel", 4);
        var track = Load();
        Assert.Equal("Steel 4/5, Pilot 0/1, Scout: Blueprint 0/1, Hauler: Blueprint 0/1", Show(track, "Fleet"));
        Assert.Equal("Steel 4/5, Pilot 0/1, Scout: Blueprint 0/1, Hauler: Blueprint 0/1", Show(FindGoal(track, "Fleet").GetShortfalls()));
        Assert.Equal(0.2, FindGoal(track, "Fleet").GetCompletion()!.Value, 3);
        // What a finished one used up counts as had.
        Progress().Finish(List, "Hauler");
        Assert.Equal("Steel 4/5, Pilot 0/1, Scout: Blueprint 0/1, Hauler: Blueprint 1/1", Show(Load(), "Fleet"));
        // It's ready once it has its own and what it includes is finished.
        Progress().SetHave("Steel", 2);
        Progress().SetHave("Pilot", 1);
        track = Load();
        Assert.False(FindGoal(track, "Fleet").IsReady());
        Progress().Finish(List, "Scout");
        Progress().SetHave("Steel", 2);
        track = Load();
        Assert.True(FindGoal(track, "Fleet").IsReady());
    }

    [Fact]
    public void Loops_are_refused_and_one_written_by_hand_ends()
    {
        var track = Load();
        Goal Node(string title) => FindGoal(track, title);
        Assert.False(Node("Scout").CanInclude(Node("Fleet")));
        Assert.False(Node("Scout").CanInclude(Node("Scout")));
        Assert.True(Node("Scout").CanInclude(Node("Hauler")));
        Editor().Include(List, "Scout", "Fleet");
        track = Load();
        Assert.Equal(["Scout", "Hauler"], Node("Fleet").GetAllIncludes().Select(g => g.Definition.Title));
        Assert.Equal(["Fleet", "Hauler"], Node("Scout").GetAllIncludes().Select(g => g.Definition.Title));
    }

    [Fact]
    public void Cards_hold_what_is_included_across_lists()
    {
        Write("lists/a.yaml", "entries:\n  - title: Big\n    card: big\n    needs: [One]\n");
        Write("lists/b.yaml", "entries:\n  - title: Small\n    card: small\n    needs: [Two]\n  - title: Copy\n    card: SMALL\n");
        var track = new Playthrough(ListFiles.Lists(dir.Path, "main"), ListFiles.LoadProgress(dir.Path, "main"), [new WebPageCard("big", "https://x.example/big") { Id = "big", Includes = ["small", "bare", "gone"] }, new WebPageCard("small", "https://x.example/small") { Id = "small" }, new WebPageCard("bare", "https://x.example/bare") { Id = "bare", Includes = ["small"] }]);
        Assert.Equal(["small", "bare"], track.FindCard("big")!.Includes.Select(card => card.Id));
        Assert.Equal(["One", "Two"], track.FindCard("big")!.GetTotals().Select(n => n.Item.Name));
        Assert.Equal(["big", "bare"], track.FindCard("small")!.IncludedBy.Select(card => card.Id));
        Assert.Equal(["Small", "Copy"], Assert.Single(new ProgressAudit(track).FindSharedCards()).Goals.Select(g => g.Definition.Title));
    }

    [Fact]
    public void A_card_without_a_goal_counts_what_it_includes_even_in_later()
    {
        Write("lists/b.yaml", "entries:\n  - title: Small\n    card: small\n    needs: [Two]\n");
        Write("playthroughs/main/progress.yaml", "entries:\n  - list: b\n    title: Small\n    place: later\n");
        var track = new Playthrough(ListFiles.Lists(dir.Path, "main"), ListFiles.LoadProgress(dir.Path, "main"), [new WebPageCard("bare", "https://x.example/bare") { Id = "bare", Includes = ["small"] }, new WebPageCard("small", "https://x.example/small") { Id = "small" }]);
        Assert.Equal(["Two"], track.FindCard("bare")!.GetTotals().Select(n => n.Item.Name));
    }

    [Fact]
    public void Every_goal_is_worked_on_until_it_is_put_in_later()
    {
        Assert.Equal("Working Working Working", Places());
        Assert.False(File.Exists(Path.Combine(dir.Path, "playthroughs", "main", "progress.yaml")) && Read("playthroughs/main/progress.yaml").Contains("working"));
        Progress().PutInLater(List, "Fleet");
        Assert.Equal("Working Working Later", Places());
        Assert.Equal("Scout: Blueprint 0/1, Pilot 0/1, Hauler: Blueprint 0/1, Steel 0/3", Show(Load().GetShortfalls()));
        var before = Read("playthroughs/main/progress.yaml");
        var started = Progress().Start([(List, "Fleet")]);
        Assert.Equal("Working Working Working", Places());
        Assert.Contains("title: Fleet\n    place: working\n", Read("playthroughs/main/progress.yaml"));   // always written out
        GameFiles.Undo(dir.Path, started.Changes);
        Assert.Equal(before, Read("playthroughs/main/progress.yaml"));
    }

    [Fact]
    public void A_finished_goal_that_is_unticked_is_worked_on()
    {
        Progress().PutInLater(List, "Hauler");
        Progress().PutInLater(List, "Fleet");
        Progress().Finish(List, "Scout");
        Progress().Finish(List, "Hauler");
        Assert.Equal("Finished Finished Later", Places());
        Progress().SetState(List, "Scout", false);
        Progress().SetState(List, "Hauler", false);
        Assert.Equal("Working Working Later", Places());   // even one that was in Later before
    }

    [Fact]
    public void A_goal_for_later_is_left_out_of_a_total_unless_the_bigger_one_is_too()
    {
        Progress().PutInLater(List, "Hauler");
        Assert.Equal("Steel 0/2, Pilot 0/1, Scout: Blueprint 0/1", Show(Load(), "Fleet"));
        Progress().PutInLater(List, "Fleet");
        Assert.Equal("Steel 0/5, Pilot 0/1, Scout: Blueprint 0/1, Hauler: Blueprint 0/1", Show(Load(), "Fleet"));
    }

    [Fact]
    public void Deleting_a_goal_takes_it_out_of_what_includes_it_and_drops_its_parts()
    {
        Progress().SetHave(Part("Scout"), 1);
        Editor().RemoveGoal(List, "Scout");
        Assert.Equal(["Hauler"], List.Goals[1].Includes);
        Assert.Empty(Audit().FindUnneededHeld());
    }

    [Fact]
    public void Renaming_a_goal_takes_its_parts_and_mentions_along_in_every_playthrough()
    {
        var second = Playthroughs.Create("Second", "main", copyOwn: false);
        foreach (var user in new[] { "main", second }) Progress(user).SetHave(Part("Scout"), 1);
        Editor().RenameGoal(List, "Scout", "Ranger");
        Assert.Equal(["Ranger", "Hauler"], List.Goals[2].Includes);
        Assert.Equal((1, 1, 0), (Load().GetAmountHeld(Part("Ranger")), Load(second).GetAmountHeld(Part("Ranger")), Load().GetAmountHeld(Part("Scout"))));
    }

    [Fact]
    public void A_need_becomes_a_part_with_its_tick_only_when_nothing_else_needs_the_name()
    {
        Editor().AddNeed(List, "Scout", "Engine", null, true);
        Progress().SetHave("Engine", 1);
        Progress().SetHave("Pilot", 1);
        Editor().SetPart(List, "Scout", "Engine", true);
        Editor().SetPart(List, "Scout", "Pilot", true);
        Assert.Equal((1, 0, 0, 1), (Load().GetAmountHeld(Part("Scout", "Engine")), Load().GetAmountHeld("Engine"), Load().GetAmountHeld(Part("Scout", "Pilot")), Load().GetAmountHeld("Pilot")));
        Assert.True(List.Goals[0].Needs.Single(n => n.Name == "Engine") is { GoalSpecific: true, Consumed: true });
        Editor().SetPart(List, "Scout", "Engine", false);
        Assert.Equal((0, 1), (Load().GetAmountHeld(Part("Scout", "Engine")), Load().GetAmountHeld("Engine")));
    }

    [Fact]
    public void A_need_changes_all_at_once_or_not_at_all()
    {
        var second = Playthroughs.Create("Second", "main", copyOwn: false);
        Editor().AddNeed(List, "Scout", "Engine", null, false);
        Editor().AddNeed(List, "Fleet", "Engine", null, false);
        foreach (var user in new[] { "main", second }) Progress(user).SetHave("Engine", 1);
        Requirement Of(string goal, string name) => FindGoal(Load(), goal).Definition.Needs.Single(n => n.Name == name);
        void Change(string goal, RequirementChange was, RequirementChange to) => Editor().ChangeNeed(List, goal, was, to, everywhere: true);
        RequirementChange engine = new("Engine", null, false, false, false), motor = new("Motor", 3, true, true, true), drive = new("Drive", null, false, false, false);

        // For this goal alone, the others keep theirs.
        Change("Scout", engine, motor);
        Assert.True(Of("Scout", "Motor") is { Amount: 3, Consumed: true, GoalSpecific: true, Optional: true });
        Assert.True(Of("Fleet", "Engine") is { Amount: null, Consumed: false, GoalSpecific: false, Optional: false });
        // What's had of a part goes along when it gets another name and is shared from then on.
        foreach (var user in new[] { "main", second }) Progress(user).SetHave(Part("Scout", "Motor"), 2);
        Change("Scout", motor, drive);
        Assert.True(Of("Scout", "Drive") is { Amount: null, Consumed: false, GoalSpecific: false, Optional: false });
        Assert.Equal((2, 2), (Load().GetAmountHeld("Drive"), Load(second).GetAmountHeld("Drive")));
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
        Progress().SetHave(Part("Scout"), 1);
        Editor().RenameNeed("Blueprint", "Fleet plan");
        Editor().SetUsedUp("Fleet plan", true);
        Assert.Equal(["Blueprint", "Blueprint", "Fleet plan"], List.Goals.Select(e => e.Needs.Single(n => n.Name.Contains("lan") || n.Name == "Blueprint").Name));
        Editor().RenameNeedHere(List, "Scout", "Blueprint", "Schematic");
        Assert.Equal(1, Load().GetAmountHeld(Part("Scout", "Schematic")));
        Editor().RemoveNeed(List, "Scout", "Schematic");
        Assert.Empty(Audit().FindUnneededHeld());
    }

    [Fact]
    public void A_need_moves_to_another_goal_with_its_links_and_what_is_had_of_it()
    {
        Editor().AddLink(List, "Scout", "Blueprint", new ListLink("Where", "https://x.example/b"));
        Progress().SetHave(Part("Scout"), 1);
        Editor().MoveNeedTo(List, "Scout", "Blueprint", "Fleet");
        Assert.Equal("https://x.example/b", Assert.Single(List.Goals[2].Needs.Single(n => n.GoalSpecific).Links).Url);
        Assert.Equal((0, 1), (Load().GetAmountHeld(Part("Scout")), Load().GetAmountHeld(Part("Fleet"))));
        Assert.Throws<ArgumentException>(() => Editor().MoveNeedTo(List, "Scout", "Pilot", "Fleet"));
    }

    [Fact]
    public void Renaming_a_need_reaches_its_kept_page_and_what_was_spent()
    {
        var terms = new TermFile(dir.Path);
        terms.Keep(new Term("Paint", "https://x.example/paint"));
        Progress().Finish(List, "Hauler");
        Progress().Spend(Load().GetOptionalShortfalls().Single(), 1);
        Editor().RenameNeed("Paint", "Red paint");
        Assert.Equal(new Term("Red paint", "https://x.example/paint"), Assert.Single(terms.Load().Terms));
        Assert.Empty(Load().GetOptionalShortfalls());
    }

    [Fact]
    public void Grouping_refuses_goals_with_a_card_or_others_inside()
    {
        Write("lists/ships.yaml", "entries:\n  - title: A\n    card: a\n  - title: B\n    includes: [C]\n  - title: C\n  - title: D\n");
        Assert.Throws<ArgumentException>(() => Editor().Group(List, ["A"], "D"));
        Assert.Throws<ArgumentException>(() => Editor().Group(List, ["B"], "D"));
        Editor().Group(List, ["C"], "D");
        Assert.Empty(List.Goals[1].Includes);
    }

    [Fact]
    public void Files_from_before_this_stay_as_they_are_until_something_changes()
    {
        const string progress = "# mine\nhave:\n  - Steel\nentries:\n  - list: ships\n    title: Scout\n    place: finished   # yay\n";
        Write("playthroughs/main/progress.yaml", progress);
        Progress().SetHave("Pilot", 1);
        Assert.StartsWith(progress.Replace("  - Steel\n", "  - Steel\n  - name: Pilot\n    date: 2026-12-01\n"), Read("playthroughs/main/progress.yaml"));
        Assert.Equal("Finished Working Working", Places());
    }

    [Fact]
    public void A_change_that_fails_halfway_puts_everything_back()
    {
        var before = Read("lists/ships.yaml");
        Assert.Throws<ArgumentException>(() => GameFiles.Change(dir.Path, () =>
        {
            Progress().SetHave("Steel", 1);
            Editor().Include(List, "Scout", "Hauler");
            throw new ArgumentException("no");
        }));
        Assert.Equal(before, Read("lists/ships.yaml"));
        Assert.False(File.Exists(dir.Combine("playthroughs", "main", "progress.yaml")));
    }
}
