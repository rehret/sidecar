using Sidecar.Core.Lists;
using Sidecar.Core.Notes;
using Sidecar.Core.Yaml;

namespace Sidecar.Core.Tests.Lists;

public sealed class ListTests : IDisposable
{
    private readonly TempDir dir = new();
    public ListTests() => Directory.CreateDirectory(dir.Path);
    public void Dispose() => dir.Dispose();

    private sealed class Bin : IRecycleBin
    {
        public void Delete(string path) => File.Delete(path);
        public void DeleteFolder(string path) => Directory.Delete(path, true);
    }

    private const string Builds = """
        # my builds
        name: Builds
        entries:
          - title: Long   # for endurance
            links:
              - title: Build page
                url: https://a.example/1
            needs:
              - Steady Aim
              - name: Alloy
                amount: 3
                usedUp: true
              - name: Rank
                amount: 8
          - title: Boss
            needs:
              - name: steady  AIM
              - name: Alloy
                amount: 5
                usedUp: true
              - name: Rank
                amount: 12

        """;

    private void Write(string path, string text)
    {
        var full = dir.Combine(path.Split('/'));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text.Replace("\r\n", "\n"));
    }

    private string Read(string path) => File.ReadAllText(dir.Combine(path.Split('/')));
    private ListEditor Editor(string playthrough = "main") => new(dir.Path, playthrough, new Bin());
    private Tracker Track(string playthrough = "main") => new(ListFiles.Lists(dir.Path, playthrough), ListFiles.LoadProgress(dir.Path, playthrough));
    private Playthrough Playthrough(string playthrough = "main") => new(ListFiles.Lists(dir.Path, playthrough), ListFiles.LoadProgress(dir.Path, playthrough));
    private ProgressAudit Audit() => new(Playthrough());
    private GoalListDefinition List(string playthrough = "main") => ListFiles.Lists(dir.Path, playthrough).Single();
    private static string Show(IEnumerable<ItemShortfall> needs) => string.Join(", ", needs.Select(n => $"{n.Name} {n.Have}/{n.Total}"));

    [Fact]
    public void Kept_needs_take_the_highest_amount_and_used_up_ones_add_up()
    {
        Write("lists/builds.yaml", Builds);
        Editor().SetHave("ALLOY", 3);
        Assert.Equal("Steady Aim 0/1, Alloy 3/8, Rank 0/12", Show(Track().Requirements.GetShortfalls()));
        Assert.Equal("Steady Aim 0/1, Alloy 3/3, Rank 0/8", Show(Track().Requirements.GetShortfalls(new GoalId("builds", "long"))));
    }

    [Fact]
    public void Ready_looks_at_an_entrys_own_amounts_and_one_tick_counts_everywhere()
    {
        Write("lists/builds.yaml", Builds);
        var editor = Editor();
        editor.SetHave("Steady Aim", 1);
        editor.SetHave("Alloy", 3);
        editor.SetHave("Rank", 8);
        var track = Track();
        Assert.Equal([true, false], track.Lists[0].Entries.Select(track.Requirements.IsReady));
        Assert.Equal("steady  AIM 1/1, Alloy 3/5, Rank 8/12", Show(track.Requirements.GetShortfalls(new GoalId("builds", "Boss"))));
    }

    [Fact]
    public void Finished_entries_stop_counting()
    {
        Write("lists/builds.yaml", Builds);
        Editor().SetState(List(), "Long", true);
        Assert.Equal("Boss", Assert.Single(Track().Status.GetUnfinishedGoals()).Entry.Title);
        Assert.Equal("steady  AIM 0/1, Alloy 0/5, Rank 0/12", Show(Track().Requirements.GetShortfalls()));
    }

    [Fact]
    public void A_goal_always_says_its_place_and_a_missing_or_unknown_one_is_reported()
    {
        Write("lists/builds.yaml", Builds);
        Write("playthroughs/main/progress.yaml", "entries:\n  - list: builds\n    title: Long\n    place: Later\n  - list: builds\n    title: Boss\n    place: someday\n  - list: builds\n    title: Gone\n");
        Assert.Equal([GoalPlace.Later, GoalPlace.Working], List().Entries.Select(e => Track().Status.GetPlace(List(), e)));
        Assert.Equal(["\"Boss\": place can be working, later or finished, not \"someday\".", "\"Gone\" has no place. It can be working, later or finished."], Track().State.Problems);
        Editor().Start([(List(), "Long")]);
        Assert.Contains("title: Long\n    place: working\n", Read("playthroughs/main/progress.yaml"));
        Assert.EndsWith("  - list: builds\n    title: Gone\n", Read("playthroughs/main/progress.yaml"));   // left as written
        Editor().RenameEntry(List(), "Boss", "Big boss");   // an unknown place is kept as written
        Assert.Contains("title: Big boss\n    place: someday\n", Read("playthroughs/main/progress.yaml"));
        Editor().Finish(List(), "Big boss");
        Editor().PutInLater(List(), "Big boss");            // finished stays finished
        Assert.Equal(GoalPlace.Finished, Track().Status.GetPlace(List(), List().Entries[1]));
    }

    [Fact]
    public void Finishing_spends_only_what_is_used_up_and_undo_gives_it_back()
    {
        Write("lists/builds.yaml", Builds);
        var editor = Editor();
        foreach (var (name, amount) in new[] { ("Steady Aim", 1), ("Alloy", 5), ("Rank", 8) }) editor.SetHave(name, amount);
        var finished = editor.Finish(List(), "long");
        Assert.Equal((1, 2, 8), (Track().Requirements.GetAmountHeld("Steady Aim"), Track().Requirements.GetAmountHeld("Alloy"), Track().Requirements.GetAmountHeld("Rank")));
        Assert.Equal("Boss", Assert.Single(Track().Status.GetUnfinishedGoals()).Entry.Title);
        Assert.Empty(editor.Finish(List(), "Long").Spent);       // a second time costs nothing
        editor.SetHave("Alloy", 4);                              // found two more since
        editor.Undo(finished);
        Assert.Equal(7, Track().Requirements.GetAmountHeld("Alloy"));
        Assert.False(Track().Status.IsFinished(List(), List().Entries[0]));
        editor.SetHave("Alloy", 1);                              // finished anyway, with too few
        Assert.Equal(1, Assert.Single(editor.Finish(List(), "Long").Spent).Amount);
        Assert.Equal(0, Track().Requirements.GetAmountHeld("Alloy"));
    }

    [Fact]
    public void Leftover_progress_can_be_given_to_an_entry_or_a_need()
    {
        Write("lists/builds.yaml", Builds);
        Write("playthroughs/main/progress.yaml", "have:\n  - name: Aloy\n    amount: 4\nentries:\n  - list: builds\n    title: Lnog\n    place: later\n");
        var leftover = Assert.Single(Audit().FindLeftoverProgress(Playthrough().Lists.Single()));
        Assert.Equal(["Aloy"], Audit().FindUnneededHeld().Select(n => n.Name));
        Editor().Reattach(List(), leftover, "Long");
        Editor().ReattachHave("Aloy", "Alloy");
        Assert.Empty(Audit().FindLeftoverProgress(Playthrough().Lists.Single()));
        Assert.Empty(Audit().FindUnneededHeld());
        Assert.Equal((GoalPlace.Later, 4), (Track().Status.GetPlace(List(), List().Entries[0]), Track().Requirements.GetAmountHeld("Alloy")));
    }

    [Fact]
    public void A_need_renamed_in_one_entry_becomes_another_thing()
    {
        Write("lists/builds.yaml", Builds);
        Editor().RenameNeedHere(List(), "Long", "Rank", "Standing");
        Editor().RenameNeedHere(List(), "Long", "Steady Aim", "alloy 2");
        Assert.Equal(["alloy 2", "Alloy", "Standing"], List().Entries[0].Needs.Select(n => n.Name));
        Assert.Equal("Rank", List().Entries[1].Needs[2].Name);
        Assert.Throws<ArgumentException>(() => Editor().RenameNeedHere(List(), "Long", "Standing", "ALLOY"));
    }

    [Fact]
    public void Entries_that_disagree_about_a_kind_are_flagged_and_count_as_used_up()
    {
        Write("lists/a.yaml", "entries:\n  - title: A\n    needs:\n      - name: Ore\n        amount: 2\n        usedUp: true\n  - title: B\n    needs:\n      - Ore\n");
        Assert.Equal(["Ore"], Audit().FindConsumedConflicts());
        Assert.Equal("Ore 0/3", Show(Track().Requirements.GetShortfalls()));
        Editor().SetUsedUp("Ore", false);
        Assert.Empty(Audit().FindConsumedConflicts());
        Assert.Equal("Ore 0/2", Show(Track().Requirements.GetShortfalls()));
    }

    private string TwoPlaythroughs()
    {
        Write("lists/builds.yaml", Builds);
        return Editor().CreatePlaythrough("Second", copyOwn: false);
    }

    [Fact]
    public void Renaming_a_need_reaches_every_list_in_the_game_and_never_replaces_another_count()
    {
        var second = TwoPlaythroughs();
        var own = Editor(second).CreateList("Own", shared: false);
        GoalListDefinition Own() => ListFiles.Lists(dir.Path, second).Single(l => l.File == own);
        Editor(second).AddEntry(Own(), "X");
        Editor(second).AddNeed(Own(), "X", "Level", 9, false);
        Editor(second).SetHave("Level", 7);
        Editor(second).SetHave("Rank", 1);
        Assert.Throws<ArgumentException>(() => Editor().RenameNeed("Rank", "Level"));
        Assert.Equal((7, 1), (Track(second).Requirements.GetAmountHeld("Level"), Track(second).Requirements.GetAmountHeld("Rank")));
        Assert.Equal(1, Editor().RenameNeed("Level", "Standing"));
        Assert.Equal("Standing", Own().Entries[0].Needs[0].Name);
        Assert.Equal(7, Track(second).Requirements.GetAmountHeld("Standing"));
    }

    [Fact]
    public void A_change_across_files_does_nothing_when_one_of_them_cant_be_read()
    {
        var second = TwoPlaythroughs();
        Editor().SetState(List(), "Long", true);
        Editor().SetHave("Rank", 8);
        Write($"playthroughs/{second}/progress.yaml", "entries: [ {list: old-list");
        var (list, progress) = (Read("lists/builds.yaml"), Read("playthroughs/main/progress.yaml"));
        Assert.Throws<IOException>(() => Editor().RenameEntry(List(), "Long", "Longer"));
        Assert.Throws<IOException>(() => Editor().RemoveEntry(List(), "Long"));
        Assert.Throws<IOException>(() => Editor().RenameNeed("Rank", "Level"));
        Assert.Equal((list, progress), (Read("lists/builds.yaml"), Read("playthroughs/main/progress.yaml")));
        Assert.Equal("old-list-2", Editor().CreateList("Old list", shared: true));
    }

    [Fact]
    public void Huge_amounts_stop_at_the_largest_number()
    {
        Write("lists/a.yaml", "entries:\n  - title: A\n    needs: &n\n".Replace(" &n", "") + "      - {name: Ore, amount: 2000000000, usedUp: true}\n  - title: B\n    needs:\n      - {name: Ore, amount: 2000000000, usedUp: true}\n");
        Assert.Equal(int.MaxValue, Track().Requirements.GetShortfalls().Single().Total);
    }

    [Fact]
    public void A_goal_worked_on_and_nothing_more_is_never_a_leftover_and_can_take_one()
    {
        Write("lists/builds.yaml", Builds);
        Write("playthroughs/main/progress.yaml", "entries:\n  - list: builds\n    title: Gone\n    place: finished\n  - list: old\n    title: X\n    place: working\n  - list: builds\n    title: Lost\n    place: working\n");
        Editor().AddEntry(List(), "New");
        Editor().Start([(List(), "Long")]);
        Assert.Equal(["Gone"], Audit().FindLeftoverProgress(Playthrough().Lists.Single()).Select(l => l.Title));
        Assert.Empty(Audit().FindOrphanedProgress());
        Editor().Reattach(List(), Audit().FindLeftoverProgress(Playthrough().Lists.Single())[0], "New");
        Assert.Equal(GoalPlace.Finished, Track().Status.GetPlace(List(), List().Entries[2]));
    }

    [Fact]
    public void Changing_progress_keeps_what_the_user_wrote_beside_it()
    {
        Write("lists/builds.yaml", Builds);
        Write("playthroughs/main/progress.yaml", "entries:\n  # started in spring\n  - list: builds   # mine\n    title: Long\n    place: later\n");
        On(5).SetState(List(), "Long", true);
        Assert.Equal("entries:\n  # started in spring\n  - list: builds   # mine\n    title: Long\n    place: finished\n    date: 2026-12-05\n", Read("playthroughs/main/progress.yaml"));
    }

    [Fact]
    public void Moving_an_entry_takes_the_comment_above_it_along()
    {
        Write("lists/a.yaml", "entries:\n  - title: A\n    notes: |\n      text\n      # not a comment\n  # about B\n  # more\n  - title: B\n  # about C\n  - title: C\n");
        Editor().MoveEntry(List(), "C", -1);
        Assert.Equal("entries:\n  - title: A\n    notes: |\n      text\n      # not a comment\n  # about C\n  - title: C\n  # about B\n  # more\n  - title: B\n", Read("lists/a.yaml"));
        Editor().MoveEntry(List(), "C", -1);
        Assert.StartsWith("entries:\n  # about C\n  - title: C\n  - title: A\n", Read("lists/a.yaml"));
        Assert.EndsWith("      # not a comment\n  # about B\n  # more\n  - title: B\n", Read("lists/a.yaml"));
    }

    [Fact]
    public void A_page_title_with_odd_line_breaks_becomes_one_line()
    {
        Write("lists/builds.yaml", Builds);
        Assert.Equal("One two three", Editor().AddEntry(List(), "One\u2028two\r\nthree", new("One\u2028two", "https://p.example")));
        Assert.Equal("One two", List().Entries[2].Links[0].Title);
    }

    [Fact]
    public void Progress_for_a_deleted_list_can_be_found()
    {
        Write("lists/builds.yaml", Builds);
        Write("playthroughs/main/progress.yaml", "entries:\n  - list: gone\n    title: Old\n    place: later\n");
        var orphan = Assert.Single(Audit().FindOrphanedProgress());
        Editor().Reattach(List(), orphan, "Long");
        Assert.Empty(Audit().FindOrphanedProgress());
        Assert.Equal(GoalPlace.Later, Track().Status.GetPlace(List(), List().Entries[0]));
    }

    [Fact]
    public void One_mistake_is_reported_and_the_rest_loads()
    {
        Write("lists/odd.yaml", "entries:\n  - title: A\n    links: nope\n    needs:\n      - name: X\n        amount: 10k\n      - amount: 2\n  - notes: no title\n  - title: a\n  - B\n  - title: C\n");
        var list = List();
        Assert.True(list.Readable);
        Assert.Equal("odd", list.Name);
        Assert.Equal(["A", "C"], list.Entries.Select(e => e.Title));
        Assert.Equal(6, list.Problems.Count);
        Assert.Equal("X", Assert.Single(list.Entries[0].Needs).Name);
    }

    [Theory]
    [InlineData("name: [A\npages: }")]
    [InlineData("- just\n- a list")]
    [InlineData("a: &x 1\nb: *x")]
    public void An_unreadable_file_says_so_and_refuses_changes(string text)
    {
        Write("playthroughs/main/progress.yaml", text);
        var progress = ListFiles.LoadProgress(dir.Path, "main");
        Assert.False(progress.Readable);
        Assert.Single(progress.Problems);
        Assert.Throws<YamlPatchException>(() => Editor().SetHave("X", 1));
        Assert.Equal(text, Read("playthroughs/main/progress.yaml"));
    }

    [Fact]
    public void Have_keeps_one_line_per_name()
    {
        Write("playthroughs/main/progress.yaml", "# mine\nhave:\n  - Rank\n  - name: rank\n    amount: 4   # so far\n  - name: 'Mod: Z #2'\n");
        On(5).SetHave("Rank", 5);
        Assert.Equal("# mine\nhave:\n  - name: rank\n    amount: 5   # so far\n    date: 2026-12-05\n  - name: 'Mod: Z #2'\n", Read("playthroughs/main/progress.yaml"));
        Editor().SetHave("rank", 1);
        Editor().SetHave("mod: z #2", 0);
        Assert.Equal(1, Assert.Single(ListFiles.LoadProgress(dir.Path, "main").Have).Value);
        Editor().SetHave("rank", 0);
        Editor().SetHave("New", 2);
        Assert.Equal("NEW", Assert.Single(ListFiles.LoadProgress(dir.Path, "main").Have).Key);
    }

    [Fact]
    public void Editing_an_entry_changes_only_what_was_asked()
    {
        Write("lists/builds.yaml", Builds);
        var editor = Editor();
        editor.AddNeed(List(), "long", "Core", 2, usedUp: true);
        editor.SetAmount(List(), "Long", "steady aim", 2);       // was just a name
        editor.AddLink(List(), "Long", "Core", new("Wiki", "https://w.example/core"));
        editor.AddLink(List(), "Boss", null, new(null, "https://b.example"));
        editor.AddLink(List(), "Boss", null, new("Again", "https://b.example"));
        editor.SetNotes(List(), "Boss", "Two\nlines");
        editor.MoveEntry(List(), "Boss", -1);
        var list = List();
        Assert.Empty(list.Problems);
        Assert.Equal(["Boss", "Long"], list.Entries.Select(e => e.Title));
        Assert.Equal("Two\nlines", list.Entries[0].Notes);
        Assert.Equal("https://b.example", Assert.Single(list.Entries[0].Links).Url);
        Assert.Equal(2, list.Entries[1].Needs[0].Amount);
        Assert.Equal("Wiki", Assert.Single(list.Entries[1].Needs[3].Links).Title);
        Assert.Contains("# for endurance", Read("lists/builds.yaml"));

        editor.RemoveLink(list, "Boss", null, new(null, "https://b.example"));
        editor.RemoveNeed(list, "Long", "core");
        editor.SetNotes(list, "Boss", "");
        Assert.Empty(List().Entries[0].Links);
        Assert.Equal("", List().Entries[0].Notes);
        Assert.Equal(3, List().Entries[1].Needs.Count);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("X")]
    public void Links_can_be_renamed_and_moved_where_they_are(string? need)
    {
        var pad = need is null ? "    " : "        ";
        var links = $"{pad}links:\n{pad}  # the map\n{pad}  - title: Long page title\n{pad}    url: https://a.example   # checked\n{pad}  - https://b.example\n{pad}  - title: C\n{pad}    url: https://c.example\n";
        Write("lists/a.yaml", "entries:\n  - title: A\n" + (need is null ? links : "    needs:\n      - name: X\n" + links));
        IReadOnlyList<ListLink> Links() => need is null ? List().Entries[0].Links : List().Entries[0].Needs[0].Links;
        void Update(int i, ListLink to) => Editor().UpdateLink(List(), "A", need, Links()[i], to);

        Update(0, new("Map", "https://a.example"));
        Update(1, new("Guide", "https://b.example/2"));
        Editor().MoveLink(List(), "A", need, Links()[0], 1);
        Editor().MoveLink(List(), "A", need, Links()[0], -1);   // already first
        Assert.Equal([new("Guide", "https://b.example/2"), new("Map", "https://a.example"), new("C", "https://c.example")], Links());
        Assert.Contains($"{pad}  # the map\n{pad}  - title: Map\n{pad}    url: https://a.example   # checked\n", Read("lists/a.yaml"));

        Update(2, new("", "https://c.example"));
        Assert.Equal("https://c.example", Links()[2].Label);
        Assert.Throws<ArgumentException>(() => Update(2, new("C", "https://a.example")));
        Assert.Throws<ArgumentException>(() => Update(2, new("C", "file:///c")));
        Assert.Throws<Sidecar.Core.Config.GameChangedException>(() => Editor().UpdateLink(List(), "A", need, new("Gone", "https://gone.example"), new("C", "https://c.example")));
        Assert.Empty(List().Problems);
    }

    private const string Keys = """
        name: Last area
        entries:
          - title: Read the guide
          - title: North key   # the hard one
            notes: At night
            links:
              - title: North map
                url: https://m.example/n
          - title: South key
            links:
              - https://m.example/s

        """;

    [Fact]
    public void Entries_become_needs_of_a_goal_with_their_links_notes_and_ticks()
    {
        Write("lists/keys.yaml", Keys);
        Editor().CreatePlaythrough("Second", false);
        Editor().SetState(List(), "North key", true);
        Editor("second").SetState(List(), "South key", true);
        var (list, progress) = (Read("lists/keys.yaml"), Read("playthroughs/main/progress.yaml"));

        var grouped = Editor().Group(List(), ["South key", "North key"], "Open the last area");
        Assert.Empty(List().Problems);
        Assert.Equal(["Read the guide", "Open the last area"], List().Entries.Select(e => e.Title));
        var goal = List().Entries[1];
        Assert.Equal(["North key", "South key"], goal.Needs.Select(n => n.Name));
        Assert.Equal(new ListLink("North map", "https://m.example/n"), goal.Needs[0].Links.Single());
        Assert.Equal("https://m.example/s", goal.Needs[1].Links.Single().Url);
        Assert.Equal("North key: At night", goal.Notes.Trim());
        Assert.Equal((1, 0), (Track().Requirements.GetAmountHeld("North key"), Track().Requirements.GetAmountHeld("South key")));
        Assert.Equal((0, 1), (Track("second").Requirements.GetAmountHeld("North key"), Track("second").Requirements.GetAmountHeld("South key")));
        Assert.Empty(Audit().FindLeftoverProgress(Playthrough().Lists.Single()));

        Editor().Undo(grouped);
        Assert.Equal((list, progress), (Read("lists/keys.yaml"), Read("playthroughs/main/progress.yaml")));
        Assert.Equal(0, Track("second").Requirements.GetAmountHeld("South key"));
    }

    [Fact]
    public void Grouping_adds_to_a_goal_that_is_there_and_refuses_what_cannot_be_a_need()
    {
        Write("lists/keys.yaml", Keys);
        Editor().AddNeed(List(), "Read the guide", "south KEY", 2, true);
        Editor().Group(List(), ["North key", "South key"], "read the guide");
        var goal = List().Entries.Single();
        Assert.Equal(["south KEY", "North key"], goal.Needs.Select(n => n.Name));
        Assert.Equal((2, true, "https://m.example/s"), (goal.Needs[0].Amount, goal.Needs[0].Consumed, goal.Needs[0].Links.Single().Url));

        Editor().AddEntry(List(), "Other");
        var before = Read("lists/keys.yaml");
        Assert.Throws<ArgumentException>(() => Editor().Group(List(), ["Read the guide"], "Goal"));   // has needs
        Assert.Throws<ArgumentException>(() => Editor().Group(List(), ["Other"], "OTHER"));
        Assert.Throws<ArgumentException>(() => Editor().Group(List(), [], "Goal"));
        Assert.Throws<Sidecar.Core.Config.GameChangedException>(() => Editor().Group(List(), ["Gone"], "Goal"));
        Assert.Equal(before, Read("lists/keys.yaml"));
    }

    [Fact]
    public void Undoing_a_grouping_leaves_files_changed_since_alone()
    {
        Write("lists/keys.yaml", Keys);
        var grouped = Editor().Group(List(), ["North key"], "Goal");
        Editor().AddEntry(List(), "Later");
        Assert.Throws<Sidecar.Core.Config.GameChangedException>(() => Editor().Undo(grouped));
        Assert.Contains("Later", Read("lists/keys.yaml"));
    }

    private ListEditor On(int day, string playthrough = "main") => new(dir.Path, playthrough, new Bin(), new DateOnly(2026, 12, day));
    private DateOnly? Had(string name) => Track().State.DateOf(name);
    private static DateOnly Dec(int day) => new(2026, 12, day);
    private DateOnly? Stood(string title) => Track().State.Entries.SingleOrDefault(e => e.Title == title)?.Date;

    [Fact]
    public void Progress_is_dated_when_it_goes_up_and_undo_puts_the_old_date_back()
    {
        Write("lists/builds.yaml", Builds);
        On(1).SetHave("Alloy", 4);
        On(2).SetHave("Steady Aim", 1);
        On(3).SetHave("Rank", 8);
        On(4).SetHave("Alloy", 3);       // a count going down isn't news
        Assert.Equal(Dec(1), Had("alloy"));
        Assert.Contains("  - name: Steady Aim\n    date: 2026-12-02\n", Read("playthroughs/main/progress.yaml"));
        var finished = On(7).Finish(List(), "Long");
        Assert.Equal((Dec(7), null), (Stood("Long"), Had("Alloy")));   // spent, so gone
        On(8).Undo(finished);
        Assert.Equal((null, Dec(1)), (Stood("Long"), Had("Alloy")));   // as it was before
        On(9).SetHave("Steady Aim", 0);
        Assert.Null(Had("Steady Aim"));
    }

    [Fact]
    public void Dates_survive_renames_and_grouping()
    {
        Write("lists/builds.yaml", Builds);
        On(1).SetHave("Alloy", 4);
        On(2).SetHave("Plate", 9);       // held, though nothing needs it
        On(3).Finish(List(), "Long");
        On(9).RenameEntry(List(), "Long", "Longest");
        Assert.True(Track().State.Entries.Single().Done);
        Assert.Equal(Dec(3), Stood("Longest"));
        On(9).RenameNeed("Alloy", "Plate");
        Assert.Equal((9, Dec(2)), (Track().Requirements.GetAmountHeld("Plate"), Had("Plate")));

        On(9).AddEntry(List(), "Key");
        On(10).SetState(List(), "Key", true);
        On(12).Group(List(), ["Key"], "Goal");
        Assert.Equal(Dec(10), Had("Key"));
        On(12).AddEntry(List(), "Gate");
        On(1).SetHave("Gate", 2);
        On(16).SetState(List(), "Gate", true);
        On(17).Group(List(), ["Gate"], "Goal");
        Assert.Equal((2, Dec(16)), (Track().Requirements.GetAmountHeld("Gate"), Had("Gate")));
        On(12).ReattachHave("Key", "Plate");
        Assert.Equal(Dec(10), Had("Plate"));
    }

    [Fact]
    public void Files_without_dates_and_broken_dates_still_count()
    {
        Write("lists/builds.yaml", Builds);
        Write("playthroughs/main/progress.yaml", "have:\n  - Steady Aim\n  - name: Rank\n    amount: 8\n    date: soon\nentries:\n  - list: builds\n    title: Boss\n    place: finished\n");
        Assert.Equal((1, 8, null), (Track().Requirements.GetAmountHeld("Steady Aim"), Track().Requirements.GetAmountHeld("Rank"), Had("Rank")));
        Assert.Single(Track().State.Problems);
        On(5).SetHave("Rank", 9);
        Assert.Empty(Track().State.Problems);
        Assert.Equal((Dec(5), null), (Had("Rank"), Stood("Boss")));
    }

    [Fact]
    public void Share_counts_part_of_an_amount()
    {
        Write("lists/builds.yaml", Builds);
        On(1).SetHave("Rank", 4);
        On(1).SetHave("Alloy", 50);
        Assert.Equal(0.5, Track().Requirements.GetCompletion(List().Entries[0])!.Value, 3);   // none of 1, all of 3, half of 8
    }

    [Fact]
    public void Needs_can_be_moved_within_their_entry()
    {
        Write("lists/builds.yaml", Builds);
        Editor().MoveNeed(List(), "Long", "rank", -2);
        Assert.Equal(["Rank", "Steady Aim", "Alloy"], List().Entries[0].Needs.Select(n => n.Name));
        Assert.Equal((8, 3), (List().Entries[0].Needs[0].Amount, List().Entries[0].Needs[2].Amount));
        Editor().MoveNeed(List(), "Long", "Rank", 9);
        Assert.Equal("Rank", List().Entries[0].Needs[2].Name);
    }

    [Fact]
    public void A_need_keeps_the_kind_its_name_already_has()
    {
        Write("lists/builds.yaml", Builds);
        Editor().AddEntry(List(), "Third");
        Editor().AddNeed(List(), "Third", "alloy", 1, usedUp: false);
        Assert.True(List().Entries[2].Needs[0].Consumed);
        Assert.Throws<ArgumentException>(() => Editor().AddNeed(List(), "Third", "Alloy", 1, true));
        Editor().SetUsedUp("Alloy", false);
        Assert.Equal("Alloy 0/5", Show(Track().Requirements.GetShortfalls().Where(n => n.Name == "Alloy")));
    }

    [Fact]
    public void Renaming_a_need_renames_it_everywhere_and_keeps_what_is_had()
    {
        Write("lists/builds.yaml", Builds);
        Editor().SetHave("Steady Aim", 1);
        Assert.Equal(2, Editor().RenameNeed("Steady Aim", "Calm Aim"));
        Assert.Equal("Calm Aim 1/1", Show(Track().Requirements.GetShortfalls().Take(1)));
        Assert.Equal("CALM AIM", Assert.Single(Track().State.Have).Key);
        Assert.Throws<ArgumentException>(() => Editor().RenameNeed("Calm Aim", "rank"));
    }

    [Fact]
    public void Entries_get_their_own_titles_and_keep_their_place_when_renamed()
    {
        Write("lists/builds.yaml", Builds);
        Assert.Equal("Long 2", Editor().AddEntry(List(), "Long", new("Page", "https://p.example")));
        Editor().PutInLater(List(), "Long");
        Editor().RenameEntry(List(), "Long", "Longer");
        Assert.Equal(GoalPlace.Later, Track().Status.GetPlace(List(), List().Entries[0]));
        Assert.Empty(Audit().FindLeftoverProgress(Playthrough().Lists.Single()));
        Assert.Throws<ArgumentException>(() => Editor().RenameEntry(List(), "Longer", "boss"));
        Editor().RenameEntry(List(), "Longer", "LONGER");        // only the spelling
        Assert.Equal("LONGER", List().Entries[0].Title);
        Editor().RemoveEntry(List(), "longer");
        Assert.Equal("Long 2", Assert.Single(Track().State.Entries).Title);   // added, so recorded as worked on
    }

    [Fact]
    public void Playthroughs_share_lists_but_not_progress()
    {
        Write("lists/builds.yaml", Builds);
        Assert.Equal(["main"], ListFiles.Playthroughs(dir.Path).Select(p => p.Folder));
        Editor().SetHave("Rank", 8);
        var second = Editor().CreatePlaythrough("Dark Path", copyOwn: false);
        Assert.Equal(["Dark Path", "Main"], ListFiles.Playthroughs(dir.Path).Select(p => p.Name));
        Assert.Equal(0, Track(second).Requirements.GetAmountHeld("Rank"));
        Editor(second).PutInLater(List(second), "Boss");
        Editor().RenameEntry(List(), "Boss", "Big boss");        // reaches the other playthrough's progress too
        Assert.Equal(GoalPlace.Later, Track(second).Status.GetPlace(List(second), List(second).Entries[1]));
        Editor().DeletePlaythrough(second);
        Assert.Throws<ArgumentException>(() => Editor().DeletePlaythrough("main"));
    }

    [Fact]
    public void A_playthrough_can_have_its_own_lists_and_its_own_version_of_a_shared_one()
    {
        Write("lists/builds.yaml", Builds);
        var second = Editor().CreatePlaythrough("Second", copyOwn: false);
        Editor(second).PutInLater(List(second), "Long");
        Editor(second).MakeOwn(List(second));
        Editor(second).RenameEntry(List(second), "Long", "Short");
        Editor(second).CreateList("Choices", shared: false);
        Assert.Equal(["Builds", "Choices"], ListFiles.Lists(dir.Path, second).Select(l => l.Name));
        Assert.Equal("Long", List().Entries[0].Title);
        var own = ListFiles.Lists(dir.Path, second)[0];
        Assert.Equal((false, "Short"), (own.Shared, own.Entries[0].Title));
        Assert.Equal(GoalPlace.Later, Track(second).Status.GetPlace(own, own.Entries[0]));
        Assert.Throws<IOException>(() => Editor(second).MakeShared(own));
        Editor(second).MakeShared(ListFiles.Lists(dir.Path, second)[1]);
        Assert.Equal(2, ListFiles.Lists(dir.Path, "main").Count);
    }

    [Fact]
    public void Renaming_a_need_reaches_a_shared_list_without_losing_the_other_playthroughs_tick()
    {
        Write("lists/builds.yaml", Builds);
        var second = Editor().CreatePlaythrough("Second", copyOwn: false);
        Editor(second).SetHave("Rank", 9);
        Editor().RenameNeed("Rank", "Level");
        Assert.Equal(9, Track(second).Requirements.GetAmountHeld("Level"));
        Assert.Equal(0, Track(second).Requirements.GetAmountHeld("Rank"));
    }

    [Fact]
    public void A_new_list_never_picks_up_a_deleted_ones_progress()
    {
        var file = Editor().CreateList("Builds", shared: true);
        Editor().AddEntry(List(), "Long");
        Editor().SetState(List(), "Long", true);
        Editor().DeleteList(List());
        Assert.Equal("builds", file);
        Assert.Equal("builds-2", Editor().CreateList("Builds", shared: true));
    }

    [Fact]
    public void Nothing_is_written_once_the_games_folder_is_gone()
    {
        Directory.Delete(dir.Path, true);
        Assert.Throws<DirectoryNotFoundException>(() => Editor().SetHave("X", 1));
        Assert.Throws<DirectoryNotFoundException>(() => Editor().CreateList("X", true));
        Assert.False(Directory.Exists(dir.Path));
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void Notes_written_as_a_block_can_be_changed_and_followed(string newline)
    {
        Write("lists/a.yaml", "entries:\n  - title: A\n    notes: |\n      one\n      two\n    needs:\n      - X\n  - title: B\n    notes: |\n      end\n");
        File.WriteAllText(dir.Combine("lists", "a.yaml"), Read("lists/a.yaml").Replace("\n", newline));
        Editor().SetNotes(List(), "A", "new");
        Editor().AddNeed(List(), "B", "Y", null, false);
        Assert.Equal(["new", "end"], List().Entries.Select(e => e.Notes.TrimEnd()));
        Assert.Equal(["X", "Y"], List().Entries.Select(e => e.Needs.Single().Name));
    }
}
