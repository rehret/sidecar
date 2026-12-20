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
    private GameList List => ListFiles.Lists(dir.Path, "main").Single();
    private static ListEntry Entry(Tracker track, string title) => track.Lists.SelectMany(l => l.Entries).Single(e => e.Title == title);
    private static string Show(IEnumerable<OpenNeed> needs) => string.Join(", ", needs.Select(n => $"{n.Name} {n.Have}/{n.Total}"));
    private static string Show(Tracker track, string title) => string.Join(", ", track.Total(track.NodeOf(track.Lists[0], Entry(track, title))).Select(n => $"{n.Need.Label} {n.Have}/{n.Total}"));
    private string Places() { var t = Track(); return string.Join(" ", t.Lists[0].Entries.Select(e => t.PlaceOf(t.Lists[0], e))); }
    private static NeedRef Part(string goal, string name = "Blueprint") => new(name, "ships", goal);

    [Fact]
    public void A_goal_moves_to_another_list_as_written_with_where_it_stands()
    {
        Write("lists/a.yaml", "name: A\nstages: [Plan, Build, Use]\nentries:\n  # why\n  - title: Bow\n    needs:\n      - name: Grip\n        part: true\n  - title: Other\n");
        Write("lists/b.yaml", "name: B\nentries:\n  - title: There\n");
        GameList A() => ListFiles.Lists(dir.Path, "main").Single(l => l.File == "a");
        GameList B() => ListFiles.Lists(dir.Path, "main").Single(l => l.File == "b");
        Editor().Start([(A(), "Bow")]);
        Editor().SetHave(new NeedRef("Grip", "a", "Bow"), 1);
        Editor().MoveEntryTo(A(), "Bow", B());
        Assert.Equal("name: B\nentries:\n  - title: There\n  # why\n  - title: Bow\n    needs:\n      - name: Grip\n        part: true\n", Read("lists/b.yaml"));
        var track = Track();
        Assert.Equal(1, track.Have(new NeedRef("Grip", "b", "Bow")));
        Assert.Equal(0, track.Have(new NeedRef("Grip", "a", "Bow")));
        Assert.False(track.HasSections(B()));                                  // or "There" would be in Later
        Assert.Equal(GoalPlace.Later, track.PlaceOf(A(), A().Entries[0]));     // and "Other" stays there
        // Finished stays finished, whatever the stages.
        Editor().Finish(B(), "Bow");
        Editor().MoveEntryTo(B(), "Bow", A());
        Assert.True(Track().IsFinished(A(), A().Entries[1]));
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
        GameList Of(string file) => ListFiles.Lists(dir.Path, "main").Single(l => l.File == file);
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
        Assert.Equal("Scout: Blueprint 1/1, Pilot 1/1, Hauler: Blueprint 0/1, Steel 0/5", Show(track.Needs()));
        Assert.True(track.IsReady(Entry(track, "Scout")));
        Assert.Equal(0, track.Have("Blueprint"));
        Assert.Null(track.IsUsedUp("Blueprint"));
        Assert.Empty(track.UnneededHave());
    }

    [Fact]
    public void Ticking_one_part_keeps_the_other_goals_part()
    {
        foreach (var goal in new[] { "Scout", "Hauler" }) Editor().SetHave(Part(goal), 1);
        Editor().SetHave("Blueprint", 2);
        Editor().SetHave(Part("Scout"), 0);
        Assert.Equal((0, 1, 2), (Track().Have(Part("Scout")), Track().Have(Part("Hauler")), Track().Have("Blueprint")));
    }

    [Fact]
    public void Finishing_spends_required_parts_and_unticking_needs_them_again()
    {
        Editor().SetHave(Part("Hauler"), 1);
        Editor().SetHave("Steel", 4);
        Editor().SetHave("Paint", 1);
        var finished = Editor().Finish(List, "Hauler");
        Assert.Equal((0, 1, 1), (Track().Have(Part("Hauler")), Track().Have("Steel"), Track().Have("Paint")));
        var track = Track();
        Assert.True(track.IsMet(track.Lists[0], Entry(track, "Hauler"), track.Required(Entry(track, "Hauler"))[0]));
        Editor().SetState(List, "Hauler", null, false);
        Assert.Equal(0, Track().Have(Part("Hauler")));
        Editor().Finish(List, "Hauler");
        Editor().Undo(finished with { Spent = [(Part("Hauler"), 1, Day1)] });
        Assert.Equal(1, Track().Have(Part("Hauler")));
    }

    [Fact]
    public void Nice_to_have_holds_nothing_back_and_stays_until_it_is_spent_on_the_finished_goal()
    {
        Editor().SetHave(Part("Hauler"), 1);
        Editor().SetHave("Steel", 3);
        var track = Track();
        Assert.True(track.IsReady(Entry(track, "Hauler")));
        Assert.Equal("Paint 0/1", Show(track.NiceToHave()));
        Editor().Finish(List, "Hauler");
        var paint = Assert.Single(Track().NiceToHave());
        Editor().Spend(paint, 1);
        Assert.Empty(Track().NiceToHave());
        Assert.Equal(0, Track().Have("Paint"));
        Assert.Contains("spent:", Read("playthroughs/main/progress.yaml"));
        Editor().SetState(List, "Hauler", null, false);
        Assert.DoesNotContain("spent:", Read("playthroughs/main/progress.yaml"));
        Assert.Equal("Paint 0/1", Show(Track().NiceToHave()));
    }

    [Fact]
    public void Something_required_elsewhere_is_listed_once_as_needed()
    {
        Editor().AddNeed(List, "Scout", "Paint", null, false);
        Assert.Empty(Track().NiceToHave());
        Assert.Contains("Paint 0/1", Show(Track().Needs()));
        Editor().SetHave("Paint", 1);
        Editor().Finish(List, "Hauler");
        Assert.Empty(Track().NiceToHave());          // Scout comes first
        Editor().Finish(List, "Scout");              // and spends it
        Assert.Equal("Paint 0/1", Show(Track().NiceToHave()));
    }

    [Fact]
    public void A_bigger_goal_counts_what_it_includes_once_per_name_and_per_part()
    {
        Editor().SetHave("Steel", 4);
        var track = Track();
        Assert.Equal("Steel 4/5, Pilot 0/1, Scout: Blueprint 0/1, Hauler: Blueprint 0/1", Show(track, "Fleet"));
        Assert.Equal("Steel 4/5, Pilot 0/1, Scout: Blueprint 0/1, Hauler: Blueprint 0/1", Show(track.Needs(new EntryId("ships", "Fleet"))));
        Assert.Equal(0.2, track.Share(Entry(track, "Fleet"))!.Value, 3);
        // What a finished one used up counts as had.
        Editor().Finish(List, "Hauler");
        Assert.Equal("Steel 4/5, Pilot 0/1, Scout: Blueprint 0/1, Hauler: Blueprint 1/1", Show(Track(), "Fleet"));
        // It's ready once it has its own and what it includes is finished.
        Editor().SetHave("Steel", 2);
        Editor().SetHave("Pilot", 1);
        track = Track();
        Assert.False(track.IsReady(Entry(track, "Fleet")));
        Editor().Finish(List, "Scout");
        Editor().SetHave("Steel", 2);
        track = Track();
        Assert.True(track.IsReady(Entry(track, "Fleet")));
    }

    [Fact]
    public void Loops_are_refused_and_one_written_by_hand_ends()
    {
        var track = Track();
        GoalNode Node(string title) => track.NodeOf(track.Lists[0], Entry(track, title));
        Assert.False(track.CanInclude(Node("Scout"), Node("Fleet")));
        Assert.False(track.CanInclude(Node("Scout"), Node("Scout")));
        Assert.True(track.CanInclude(Node("Scout"), Node("Hauler")));
        Editor().Include(List, "Scout", "Fleet");
        track = Track();
        Assert.Equal(["Scout", "Hauler"], track.AllSmaller(Node("Fleet")).Select(n => n.Entry!.Title));
        Assert.Equal(["Fleet", "Hauler"], track.AllSmaller(Node("Scout")).Select(n => n.Entry!.Title));
    }

    [Fact]
    public void Cards_hold_what_is_included_across_lists()
    {
        Write("lists/a.yaml", "entries:\n  - title: Big\n    card: big\n    needs: [One]\n");
        Write("lists/b.yaml", "entries:\n  - title: Small\n    card: small\n    needs: [Two]\n  - title: Copy\n    card: SMALL\n");
        var track = new Tracker(ListFiles.Lists(dir.Path, "main"), ListFiles.LoadProgress(dir.Path, "main"), new Dictionary<string, IReadOnlyList<string>> { ["big"] = ["small", "bare", "gone"], ["small"] = [], ["bare"] = ["small"] });
        Assert.Equal(["small", "bare"], track.Smaller(track.NodeOfCard("big")).Select(n => n.Card));
        Assert.Equal(["One", "Two"], track.Total(track.NodeOfCard("big")).Select(n => n.Need.Name));
        Assert.Equal(["big", "bare"], track.Bigger(track.NodeOfCard("small")).Select(n => n.Card));
        Assert.Equal(["Small", "Copy"], Assert.Single(track.SharedCards()).Goals.Select(g => g.Entry.Title));
    }

    [Fact]
    public void Sections_begin_with_the_first_start_and_only_working_ones_count()
    {
        Write("lists/ships.yaml", Ships.Replace("name: Ships\n", "name: Ships\nstages: [Want, Build, Own]\n").Replace("name: Ships\r\n", "name: Ships\nstages: [Want, Build, Own]\n"));
        Editor().SetState(List, "Hauler", "Build", false);
        Assert.Equal("Open Open Open", Places());
        Assert.DoesNotContain("working", Read("playthroughs/main/progress.yaml"));
        var before = Read("playthroughs/main/progress.yaml");
        var started = Editor().Start([(List, "Scout")]);
        Assert.Equal((1, 1), (started.Along, started.Later));
        Assert.Equal("Working Working Later", Places());
        Assert.Equal("Scout: Blueprint 0/1, Pilot 0/1, Hauler: Blueprint 0/1, Steel 0/3", Show(Track().Needs()));
        GameFiles.Undo(dir.Path, started.Changes);
        Assert.Equal(before, Read("playthroughs/main/progress.yaml"));

        Editor().Start([(List, "Scout")]);
        Editor().SetState(List, "Fleet", "Build", false);          // a stage doesn't start it
        Assert.Equal("Working Working Later", Places());
        Editor().PutInLater(List, "Scout");
        Editor().PutInLater(List, "Hauler");
        Assert.Equal("Later Later Later", Places());               // still sections
        Assert.Empty(Track().Needs());
        Editor().ShowEverything(List);
        Assert.Equal("Open Open Open", Places());
        var track = Track();
        Assert.Equal(1, track.StageOf(track.Lists[0], Entry(track, "Hauler")));   // its stage is still there
    }

    [Fact]
    public void A_finished_goal_that_is_unticked_goes_back_to_where_it_was()
    {
        Editor().Start([(List, "Scout")]);
        Editor().Finish(List, "Scout");
        Editor().Finish(List, "Hauler");
        Assert.Equal("Finished Finished Later", Places());
        Editor().SetState(List, "Scout", null, false);
        Editor().SetState(List, "Hauler", null, false);
        Assert.Equal("Working Later Later", Places());
    }

    [Fact]
    public void A_goal_for_later_is_left_out_of_a_total_unless_the_bigger_one_is_too()
    {
        Editor().Start([(List, "Fleet"), (List, "Scout")]);
        Assert.Equal("Steel 0/2, Pilot 0/1, Scout: Blueprint 0/1", Show(Track(), "Fleet"));
        Editor().PutInLater(List, "Fleet");
        Assert.Equal("Steel 0/5, Pilot 0/1, Scout: Blueprint 0/1, Hauler: Blueprint 0/1", Show(Track(), "Fleet"));
    }

    [Fact]
    public void Deleting_the_only_started_goal_leaves_the_rest_for_later()
    {
        Editor().Start([(List, "Scout")]);
        Editor().SetHave(Part("Scout"), 1);
        Editor().RemoveEntry(List, "Scout");
        Assert.Equal("Later Later", Places());
        Assert.Equal(["Hauler"], List.Entries[1].Includes);
        Assert.Empty(Track().UnneededHave());
    }

    [Fact]
    public void Renaming_a_goal_takes_its_parts_and_mentions_along_in_every_playthrough()
    {
        var second = Editor().CreatePlaythrough("Second", copyOwn: false);
        foreach (var user in new[] { "main", second }) Editor(user).SetHave(Part("Scout"), 1);
        Editor().RenameEntry(List, "Scout", "Ranger");
        Assert.Equal(["Ranger", "Hauler"], List.Entries[2].Includes);
        Assert.Equal((1, 1, 0), (Track().Have(Part("Ranger")), Track(second).Have(Part("Ranger")), Track().Have(Part("Scout"))));
    }

    [Fact]
    public void A_need_becomes_a_part_with_its_tick_only_when_nothing_else_needs_the_name()
    {
        Editor().AddNeed(List, "Scout", "Engine", null, true);
        Editor().SetHave("Engine", 1);
        Editor().SetHave("Pilot", 1);
        Editor().SetPart(List, "Scout", "Engine", true);
        Editor().SetPart(List, "Scout", "Pilot", true);
        Assert.Equal((1, 0, 0, 1), (Track().Have(Part("Scout", "Engine")), Track().Have("Engine"), Track().Have(Part("Scout", "Pilot")), Track().Have("Pilot")));
        Assert.True(List.Entries[0].Needs.Single(n => n.Name == "Engine") is { Part: true, UsedUp: true });
        Editor().SetPart(List, "Scout", "Engine", false);
        Assert.Equal((0, 1), (Track().Have(Part("Scout", "Engine")), Track().Have("Engine")));
    }

    [Fact]
    public void A_need_changes_all_at_once_or_not_at_all()
    {
        var second = Editor().CreatePlaythrough("Second", copyOwn: false);
        Editor().AddNeed(List, "Scout", "Engine", null, false);
        Editor().AddNeed(List, "Fleet", "Engine", null, false);
        foreach (var user in new[] { "main", second }) Editor(user).SetHave("Engine", 1);
        Need Of(string goal, string name) => Entry(Track(), goal).Needs.Single(n => n.Name == name);
        void Change(string goal, NeedChange was, NeedChange to) => Editor().ChangeNeed(List, goal, was, to, everywhere: true);
        NeedChange engine = new("Engine", null, false, false, false), motor = new("Motor", 3, true, true, true), drive = new("Drive", null, false, false, false);

        // For this goal alone, the others keep theirs.
        Change("Scout", engine, motor);
        Assert.True(Of("Scout", "Motor") is { Amount: 3, UsedUp: true, Part: true, Nice: true });
        Assert.True(Of("Fleet", "Engine") is { Amount: null, UsedUp: false, Part: false, Nice: false });
        // What's had of a part goes along when it gets another name and is shared from then on.
        foreach (var user in new[] { "main", second }) Editor(user).SetHave(Part("Scout", "Motor"), 2);
        Change("Scout", motor, drive);
        Assert.True(Of("Scout", "Drive") is { Amount: null, UsedUp: false, Part: false, Nice: false });
        Assert.Equal((2, 2), (Track().Have("Drive"), Track(second).Have("Drive")));
        Change("Fleet", engine, new("Core", 2, true, false, false));
        Assert.True(Of("Fleet", "Core") is { Amount: 2, UsedUp: true });

        // It's made a part, and only then turns out to have a name that's taken.
        string[] files = ["lists/ships.yaml", "playthroughs/main/progress.yaml", $"playthroughs/{second}/progress.yaml"];
        var before = files.Select(Read).ToList();
        Assert.Throws<ArgumentException>(() => Change("Scout", drive, drive with { Name = "Pilot", Part = true }));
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
        Assert.Equal(1, Track().Have(Part("Scout", "Schematic")));
        Editor().RemoveNeed(List, "Scout", "Schematic");
        Assert.Empty(Track().UnneededHave());
    }

    [Fact]
    public void A_need_moves_to_another_goal_with_its_links_and_what_is_had_of_it()
    {
        Editor().AddLink(List, "Scout", "Blueprint", new ListLink("Where", "https://x.example/b"));
        Editor().SetHave(Part("Scout"), 1);
        Editor().MoveNeedTo(List, "Scout", "Blueprint", "Fleet");
        Assert.Equal("https://x.example/b", Assert.Single(List.Entries[2].Needs.Single(n => n.Part).Links).Url);
        Assert.Equal((0, 1), (Track().Have(Part("Scout")), Track().Have(Part("Fleet"))));
        Assert.Throws<ArgumentException>(() => Editor().MoveNeedTo(List, "Scout", "Pilot", "Fleet"));
    }

    [Fact]
    public void Renaming_a_need_reaches_its_kept_page_and_what_was_spent()
    {
        var terms = new TermFile(dir.Path);
        terms.Keep(new Term("Paint", "https://x.example/paint"));
        Editor().Finish(List, "Hauler");
        Editor().Spend(Track().NiceToHave().Single(), 1);
        Editor().RenameNeed("Paint", "Red paint");
        Assert.Equal(new Term("Red paint", "https://x.example/paint"), Assert.Single(terms.Load().Terms));
        Assert.Empty(Track().NiceToHave());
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
        const string progress = "# mine\nhave:\n  - Steel\nentries:\n  - list: ships\n    title: Scout\n    done: true   # yay\n";
        Write("playthroughs/main/progress.yaml", progress);
        Editor().SetHave("Pilot", 1);
        Assert.StartsWith(progress.Replace("  - Steel\n", "  - Steel\n  - name: Pilot\n    date: 2026-12-01\n"), Read("playthroughs/main/progress.yaml"));
        Assert.Equal("Finished Open Open", Places());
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
