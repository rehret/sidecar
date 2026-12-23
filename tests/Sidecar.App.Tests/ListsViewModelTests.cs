using System.Diagnostics;
using Sidecar.App.Controls;
using Sidecar.App.Services.Dialogs;
using Sidecar.App.ViewModels;
using Sidecar.App.ViewModels.Lists;
using Sidecar.App.ViewModels.Settings;
using Sidecar.Core.Apps;
using Sidecar.Core.Config;
using Sidecar.Core.Lists;
using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Lists.Needs;
using Sidecar.Core.Lists.Tracking;

namespace Sidecar.App.Tests;

public sealed class ListsViewModelTests : IDisposable
{
    private sealed class NoApps : IProcessHost
    {
        public IEnumerable<RunningProcess> Running() => [];
        public void Start(ProcessStartInfo info) { }
    }

    private const string Builds = """
        name: Builds
        entries:
          - title: Long
            links:
              - title: Guide
                url: https://g.example/long
            needs:
              - Aim
              - name: Alloy
                amount: 3
                usedUp: true
          - title: Boss
            needs:
              - Aim
              - name: Alloy
                amount: 5
                usedUp: true
        """;

    private readonly string folder = Directory.CreateTempSubdirectory("sidecar-lists").FullName;
    private readonly FakeDialogs dialogs = new();
    private readonly MainViewModel main;
    private ListsViewModel Lists => main.Lists;
    private string Game => Path.Combine(folder, "games", "one");

    public ListsViewModelTests()
    {
        foreach (var name in new[] { "one", "two" })
            Write(name, "game.yaml", $"name: {name}\npages:\n  - title: A\n    url: https://x.example/a\n  - title: B\n    url: https://x.example/b\n");
        var store = new SettingsStore(Path.Combine(folder, "settings.yaml"));
        store.SaveConfigFolder(folder);
        main = new MainViewModel(store, new AppLauncher(new NoApps())) { Dialogs = dialogs.Set };
    }

    public void Dispose()
    {
        main.Notes.Dispose();
        Lists.Dispose();
        try { Directory.Delete(folder, true); } catch (IOException) { }
    }

    private void Write(string game, string file, string text)
    {
        var path = Path.Combine([folder, "games", game, .. file.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private void Open(string? list = Builds)
    {
        if (list is not null) Write("one", "lists/builds.yaml", list);
        main.Reload(selectFolder: "one");
    }

    private string Shown => string.Join(", ", Lists.Ready.Select(r => $"[{r.Title}]").Concat(Lists.Needs.Select(n => $"{n.Name} {n.CountText}{n.TotalText[1..]}")).Concat(Lists.Plain.Select(p => p.Title)));

    [Fact]
    public void A_game_whose_settings_cannot_be_read_shows_as_no_game()
    {
        Write("two", "game.yaml", "name: [unclosed\n");
        main.Reload(selectFolder: "two");
        Assert.IsType<UnreadableGame>(main.SelectedGame);
        Assert.False(main.HasGame);
        Assert.Equal("This game's settings couldn't be read.", main.PagesHint);
        Assert.Null(Lists.Key);
        Assert.False(main.Notes.HasGame);
    }

    [Fact]
    public void Editing_with_no_playthrough_open_says_so()
    {
        Assert.Null(Lists.Key);
        var refused = Assert.Throws<InvalidOperationException>(() => Lists.ListEditor);
        Assert.Equal("No playthrough is open.", refused.Message);
    }

    [Fact]
    public void Ticking_updates_rows_in_place_and_sinks_what_is_had()
    {
        Open();
        Assert.Equal("Aim 0 1, Alloy 0 8", Shown);
        var aim = Lists.Needs[0];
        aim.ToggleCommand.Execute(null);
        Assert.Equal("Alloy 0 8, Aim 1 1", Shown);
        Assert.Same(aim, Lists.Needs[1]);
        Lists.Needs[0].AddOneCommand.Execute(null);
        Lists.Needs[0].SetCount("nonsense");
        Lists.Needs[0].SetCount(" 3 ");
        Assert.Equal("[Long], Alloy 3 8, Aim 1 1", Shown);
    }

    [Fact]
    public void A_goals_own_links_are_reachable_from_its_needs_and_when_narrowed_to_it()
    {
        Open();
        var aim = Lists.Needs.Single(n => n.Name == "Aim");
        Assert.Equal(["Long", "Boss"], aim.Goals.Select(g => g.Definition.Title));
        Assert.Equal("https://g.example/long", Assert.Single(aim.Goals[0].Definition.Links).Url);
        Assert.False(Lists.HasFocusLinks);

        Lists.Focus = Lists.FocusChoices.Single(c => c.Label.EndsWith("Long"));
        var guide = Assert.Single(Lists.FocusLinks);
        Assert.Equal("Guide", guide.Name);
        Lists.Focus = Lists.FocusChoices.Single(c => c.Label.EndsWith("Boss"));
        Assert.Empty(Lists.FocusLinks);

        guide.OpenCommand.Execute(null);
        Assert.Equal("https://g.example/long", main.SelectedPage!.Current.AbsoluteUri);
    }

    [Fact]
    public void Goals_with_the_same_title_are_told_apart_by_their_list()
    {
        Write("one", "lists/quests.yaml", "name: Quests\nentries:\n  - title: Boss\n    needs:\n      - Aim\n");
        Open();
        var aim = Lists.Needs.Single(n => n.Name == "Aim");
        Assert.Equal(["Boss (Builds)", "Boss (Quests)", "Long"], aim.Goals.Select(aim.NameOf).Order());
    }

    [Fact]
    public void Narrowing_shows_one_entrys_own_amounts_until_it_is_finished()
    {
        Open();
        Assert.Equal(["Everything", "Only: Boss", "Only: Long"], Lists.FocusChoices.Select(c => c.Label));
        Lists.Focus = Lists.FocusChoices[2];
        Assert.Equal("Aim 0 1, Alloy 0 3", Shown);
        main.Reload();
        Assert.Equal("Only: Long", Lists.Focus!.Label);
        Lists.Needs[1].ToggleCommand.Execute(null);
        Lists.Needs[0].ToggleCommand.Execute(null);
        Assert.StartsWith("[Long]", Shown);
        Lists.Ready[0].FinishCommand.Execute(null);
        Assert.Equal("Everything", Lists.Focus!.Label);
        Assert.Equal("Alloy 0 5, Aim 1 1", Shown);
        Assert.Equal("Long: Done. Used 3 Alloy", Lists.Notice);
        Lists.UndoCommand.Execute(null);
        Assert.Null(Lists.Notice);
        Assert.Contains("[Long]", Shown);
    }

    [Fact]
    public void Reading_again_leaves_a_count_being_typed_alone()
    {
        Open();
        var raised = new List<string?>();
        Lists.Needs[1].PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        Lists.Reload();
        Assert.DoesNotContain(raised, n => string.IsNullOrEmpty(n) || n == nameof(NeedRowViewModel.CountText));
        Lists.Needs[1].SetCount("2");
        Assert.Contains(nameof(NeedRowViewModel.CountText), raised);
    }

    [Fact]
    public async Task Undo_never_reaches_another_playthrough_or_a_changed_list()
    {
        Open();
        var settings = new SettingsViewModel(main.SettingsStore, "one") { Questions = dialogs, FilePickers = dialogs, SettingsDialogs = dialogs };
        dialogs.Answers.Enqueue("Two");
        await settings.AddPlaythroughCommand.ExecuteAsync(null);
        main.Reload();
        Lists.ChosenFolder = Lists.Playthroughs[1];
        Lists.Needs[1].SetCount("3");
        Lists.Finish(Lists.Playthrough.Lists[0].Definition, "Long");
        Assert.True(Lists.CanUndo);
        Directory.Delete(Path.Combine(Game, "playthroughs", "two"), true);
        Lists.Reload();
        Assert.Equal("Main", Lists.ChosenFolder!.Name);
        Assert.False(Lists.CanUndo);
        Assert.Null(Lists.Notice);

        Lists.Finish(Lists.Playthrough.Lists[0].Definition, "Long");
        Lists.Do(() => Lists.ListEditor.RenameGoal(Lists.Playthrough.Lists[0].Definition, "Long", "Longer"));
        Assert.False(Lists.CanUndo);
    }

    [Fact]
    public void A_form_whose_entry_was_renamed_asks_which_one_it_is_for()
    {
        Open();
        Lists.StartNeedCommand.Execute(null);
        var form = Lists.Form!;
        form.Name = "Core";
        Lists.Do(() => Lists.ListEditor.RenameGoal(Lists.Playthrough.Lists[0].Definition, "Long", "Longer"));
        Assert.Equal(["Boss", "Longer"], form.Goals.Select(e => e.Title));
        form.AddCommand.Execute(null);
        Assert.Contains("Pick the entry", form.Error);
        form.Selected = form.Goals[1];
        form.AddCommand.Execute(null);
        Assert.Null(form.Error);
    }

    [Fact]
    public void A_count_still_in_its_box_never_lands_in_another_game()
    {
        Open();
        var alloy = Lists.Needs[1];
        Write("two", "lists/a.yaml", "entries:\n  - title: A\n    needs:\n      - name: Alloy\n        amount: 4\n");
        main.SelectedGame = main.Games[1];
        alloy.SetCount("9");
        Assert.Equal("Alloy 0 4", Shown);
    }

    [Fact]
    public void A_leftover_can_go_to_a_goal_that_is_only_worked_on()
    {
        Write("one", "playthroughs/main/progress.yaml", "entries:\n  - list: builds\n    title: Bos\n    place: finished\n");
        Open();
        new ProgressEditor(Game, "main").PutInLater(Lists.Playthrough.Lists[0].Definition, "Long");
        new ProgressEditor(Game, "main").Start([(Lists.Playthrough.Lists[0].Definition, "Long")]);   // leaves place: working
        Lists.Reload();
        Lists.ShowList("builds");
        Assert.Equal(["Long", "Boss"], Assert.Single(Lists.OpenList!.Leftovers).Candidates());
    }

    [Fact]
    public void A_list_made_separate_stays_marked_as_open()
    {
        Open();
        new PlaythroughEditor(Game).Create("Two", "main", copyOwn: false);
        Lists.Reload();
        Lists.ShowList("builds");
        Lists.OpenList!.MakeOwnCommand.Execute(null);
        Assert.True(Assert.Single(Lists.Lists).IsOpen);
    }

    [Fact]
    public async Task Links_are_edited_and_moved_on_the_list_screen()
    {
        Open();
        Lists.ShowList("builds");
        var entry = Lists.OpenList!.Goals[0];
        dialogs.Answers.Enqueue(new ListLink("Map", "https://m.example"));
        await entry.AddLinkCommand.ExecuteAsync(null);
        entry.Links[1].MoveUpCommand.Execute(null);
        Assert.Equal(["Map", "Guide"], entry.Links.Select(l => l.Label));
        dialogs.Answers.Enqueue(new ListLink("Route", "https://g.example/long"));
        await entry.Links[1].EditCommand.ExecuteAsync(null);
        dialogs.Answers.Enqueue(null);   // cancelled
        await entry.Links[0].EditCommand.ExecuteAsync(null);
        Assert.Equal(["Map", "Route"], entry.Links.Select(l => l.Label));
    }

    [Fact]
    public void Choices_name_their_list_once_there_are_two()
    {
        Open();
        Assert.All(Lists.FocusChoices, c => Assert.Null(c.ListName));
        Write("one", "lists/z.yaml", "name: Other\nentries:\n  - title: Long\n");
        Lists.Reload();
        Assert.Equal([null, "Builds", "Builds", "Other"], Lists.FocusChoices.Select(c => c.ListName));
        Lists.StartNeedCommand.Execute(null);
        Assert.Equal(["Builds", "Builds", "Other"], Lists.Form!.Goals.Select(c => c.ListName));
    }

    [Fact]
    public void Dropped_rows_move_on_the_list_screen()
    {
        Open();
        Lists.ShowList("builds");
        var screen = Lists.OpenList!;
        screen.ReorderWorkingCommand.Execute(new Reorder(screen.Working[0], 0, 1));
        Assert.Equal(["Boss", "Long"], screen.Goals.Select(e => e.Title));
        var boss = screen.Goals[0];
        boss.ReorderNeedsCommand.Execute(new Reorder(boss.Needs[1], 1, 0));
        Assert.Equal(["Alloy", "Aim"], boss.Needs.Select(n => n.Name));
    }

    [Fact]
    public async Task Entries_can_be_grouped_under_a_goal_and_back()
    {
        Open(Builds + "\n  - title: Key\n  - title: Door\n");
        Lists.ShowList("builds");
        var screen = Lists.OpenList!;
        dialogs.Answers.Enqueue(new GroupChoice(["Key", "Door"], "Last area"));
        await screen.GroupCommand.ExecuteAsync(null);
        Assert.Equal(["Key", "Door"], dialogs.Groupable);   // not the ones with needs
        Assert.Equal(["Long", "Boss", "Last area"], screen.Goals.Select(e => e.Title));
        Assert.True(screen.Goals[2].IsOpen);
        Assert.Equal("Last area now needs 2 more things", Lists.Notice);
        Lists.UndoCommand.Execute(null);
        Assert.Equal(["Long", "Boss", "Key", "Door"], screen.Goals.Select(e => e.Title));
        Assert.Null(main.StatusMessage);
    }

    [Fact]
    public void A_new_entry_opens_to_show_how_to_add_needs()
    {
        Open();
        Lists.ShowList("builds");
        var screen = Lists.OpenList!;
        foreach (var title in new[] { "First", "Second" })
        {
            screen.NewTitle = title;
            screen.AddGoalCommand.Execute(null);
        }
        Assert.Equal([false, false, false, true], screen.Goals.Select(e => e.IsOpen));
        Assert.True(screen.Goals[3].ShowsNeedHint);
        screen.Goals[3].AddNeedCommand.Execute(null);
        Assert.False(screen.Goals[3].ShowsNeedHint);
    }

    [Fact]
    public void Links_and_needs_keep_their_rows_when_the_files_are_read_again()
    {
        Open();
        Lists.ShowList("builds");
        var entry = Lists.OpenList!.Goals[0];
        var (link, need) = (entry.Links[0], entry.Needs[0]);
        Lists.Reload();
        Assert.Same(link, entry.Links[0]);
        Assert.Same(need, entry.Needs[0]);
    }

    [Fact]
    public async Task Dropped_pages_move_past_one_with_a_broken_address_and_stay_loaded()
    {
        Write("one", "game.yaml", "name: one\npages:\n  - title: A\n    url: https://x.example/a\n  - title: Bad\n    url: nope\n  - title: B\n    url: https://x.example/b\n  - title: C\n    url: https://x.example/c\n");
        Open();
        Lists.Open(new ListLink("Linked", "https://l.example"));
        var pages = main.Pages.ToList();
        await main.ReorderPagesCommand.ExecuteAsync(new Reorder(pages[0], 0, 3));   // dropped below the linked page
        Assert.Equal(["B", "C", "A", "Linked"], main.Pages.Select(p => p.Title));
        Assert.Same(pages[0], main.Pages[2]);
        Assert.Same(pages[3], main.SelectedPage);
        await main.ReorderPagesCommand.ExecuteAsync(new Reorder(main.Pages[3], 3, 0));   // the linked page stays
        await main.ReorderPagesCommand.ExecuteAsync(new Reorder(main.Pages[1], 1, 0));
        Assert.Equal(["C", "B", "A", "Linked"], main.Pages.Select(p => p.Title));
        Assert.Null(main.StatusMessage);
    }

    [Fact]
    public void Unticking_a_count_can_be_undone()
    {
        Open();
        Lists.Needs[1].SetCount("8");
        Lists.Needs.First(n => n.Name == "Alloy").ToggleCommand.Execute(null);
        Assert.Contains("Alloy 0 8", Shown);
        Lists.UndoCommand.Execute(null);
        Assert.Contains("Alloy 8 8", Shown);
    }

    [Fact]
    public void The_panel_stays_away_without_lists_and_shows_plain_entries_without_needs()
    {
        Open(list: null);
        Assert.False(Lists.HasPanel);
        Open("entries:\n  - title: Roof\n    notes: From an AI answer\n  - title: Docks\n");
        Assert.True(Lists.HasPanel);
        Assert.Equal("Still open", Lists.Heading);
        Assert.False(Lists.CanAddNeed);
        Assert.Equal("Roof, Docks", Shown);
        Lists.Plain[0].FinishCommand.Execute(null);
        Assert.Equal("Docks", Shown);
    }

    [Fact]
    public void A_broken_progress_file_is_shown_and_never_written()
    {
        Write("one", "playthroughs/main/progress.yaml", "have: [");
        Open();
        Assert.Contains("progress.yaml", Lists.Problem);
        Lists.Needs[0].ToggleCommand.Execute(null);
        Assert.NotNull(main.StatusMessage);
        Assert.Equal("Aim 0 1, Alloy 0 8", Shown);
        Assert.Equal("have: [", File.ReadAllText(Path.Combine(Game, "playthroughs", "main", "progress.yaml")));
    }

    [Fact]
    public void Links_share_one_page_that_survives_a_re_read_and_goes_with_the_game()
    {
        Open();
        Lists.ShowList("builds");
        Assert.False(main.ShowsPage);
        Lists.Open(new ListLink("One", "https://l.example/1"));
        Assert.True(main.ShowsPage);
        var linked = main.SelectedPage!;
        var went = new List<Uri>();
        linked.Going += went.Add;
        Lists.ShowList("builds");
        Lists.Open(new ListLink(null, "https://l.example/2"));
        Assert.True(main.ShowsPage);
        Assert.Same(linked, main.SelectedPage);
        Assert.Equal("l.example", linked.Title);
        Assert.Equal("https://l.example/2", Assert.Single(went).AbsoluteUri);
        Assert.Equal(3, main.Pages.Count);
        main.Reload(launchAutostart: false);
        Assert.Same(linked, main.SelectedPage);
        Assert.Equal(["A", "B", "l.example"], main.Pages.Select(p => p.Title));
        main.CloseLinked();
        Assert.Null(main.SelectedPage);
        Assert.True(main.ShowsHome);
        Lists.Open(new ListLink(null, "https://l.example/3"));
        main.SelectedGame = main.Games[1];
        Assert.Equal(2, main.Pages.Count);
    }

    [Fact]
    public void Picking_a_page_leaves_the_list_but_a_re_read_does_not()
    {
        Open();
        Lists.ShowList("builds");
        main.Reload();
        Assert.True(Lists.IsListOpen);
        Assert.True(Lists.Lists[0].IsOpen);
        main.SelectedPage = main.Pages[1];
        Assert.False(Lists.IsListOpen);
        Assert.False(Lists.Lists[0].IsOpen);
    }

    [Fact]
    public async Task A_page_can_start_a_list_and_be_attached_with_undo()
    {
        Open(list: null);
        dialogs.Answers.Enqueue("Routes");
        await Lists.NewListWith(new ListLink("North", "https://n.example"));
        Assert.Equal("North", Shown);
        var list = Lists.Playthrough.Lists.Single().Definition;
        Lists.Attach(list, "North", null, new ListLink("North", "https://n.example"));
        Assert.False(Lists.CanUndo);   // it was there already
        Lists.Attach(list, "North", null, new ListLink("Map", "https://m.example"));
        Assert.Equal(2, Lists.Playthrough.Lists.Single().Definition.Goals[0].Links.Count);
        Lists.UndoCommand.Execute(null);
        Assert.Equal("North", Assert.Single(Lists.Playthrough.Lists.Single().Definition.Goals[0].Links).Title);
    }

    [Fact]
    public void The_form_adds_one_need_after_another_and_knows_names_already_in_the_game()
    {
        Open();
        Lists.StartNeedCommand.Execute(null);
        var form = Lists.Form!;
        form.Name = "alloy";
        Assert.False(form.AsksKind);
        form.AddCommand.Execute(null);
        Assert.Contains("already needs", form.Error);
        form.Name = "Core";
        form.Amount = "two";
        form.AddCommand.Execute(null);
        Assert.Contains("whole number", form.Error);
        form.Amount = "2";
        form.UsedUp = true;
        form.AddCommand.Execute(null);
        Assert.Null(form.Error);
        Assert.Equal("", form.Name);
        Assert.Equal("Aim 0 1, Alloy 0 8, Core 0 2", Shown);
        form.CloseCommand.Execute(null);
        Assert.Null(Lists.Form);
    }

    [Fact]
    public async Task The_list_screen_changes_everything_in_a_list()
    {
        Open();
        Lists.ShowList("builds");
        var screen = Lists.OpenList!;
        screen.NewTitle = "Third";
        screen.AddGoalCommand.Execute(null);
        Assert.Equal("", screen.NewTitle);
        Assert.Equal(["Long", "Boss", "Third"], screen.Goals.Select(e => e.Title));
        var boss = screen.Goals[1];
        boss.IsOpen = true;
        boss.MoveUpCommand.Execute(null);
        Assert.Same(boss, screen.Goals[0]);
        Assert.True(boss.IsOpen);

        Func<RequirementChange, RequirementChange> Named(string name) => n => n with { Name = name };
        dialogs.Answers.Enqueue(Named("Steady"));
        dialogs.Answers.Enqueue(0);
        await boss.Needs[0].EditCommand.ExecuteAsync(null);
        Assert.All(screen.Goals.Take(2), e => Assert.Equal("Steady", e.Needs[0].Name));
        dialogs.Answers.Enqueue(Named("Quick"));
        dialogs.Answers.Enqueue(1);
        await boss.Needs[0].EditCommand.ExecuteAsync(null);
        Assert.Equal(["Quick", "Steady"], screen.Goals.Take(2).Select(e => e.Needs[0].Name));

        dialogs.Answers.Enqueue("Final boss");
        await boss.EditCommand.ExecuteAsync(null);
        Assert.True(screen.Goals[0].IsOpen);
        dialogs.Answers.Enqueue(true);
        await screen.Goals[0].DeleteCommand.ExecuteAsync(null);
        Assert.Equal(["Long", "Third"], screen.Goals.Select(e => e.Title));
    }

    [Fact]
    public async Task Playthroughs_made_in_settings_have_their_own_progress_and_are_remembered()
    {
        Open();
        Assert.False(Lists.HasSeveral);
        Lists.Needs[0].ToggleCommand.Execute(null);
        var settings = new SettingsViewModel(main.SettingsStore, "one") { Questions = dialogs, FilePickers = dialogs, SettingsDialogs = dialogs };
        dialogs.Answers.Enqueue("Second run");
        await settings.AddPlaythroughCommand.ExecuteAsync(null);
        Assert.Null(settings.Error);
        Assert.Equal(["Main", "Second run"], settings.Playthroughs.Select(p => p.Name));
        main.Reload();
        Assert.True(Lists.HasSeveral);
        Assert.Equal("Main", Lists.ChosenFolder!.Name);
        Lists.ChosenFolder = Lists.Playthroughs[1];
        Assert.Equal("Aim 0 1, Alloy 0 8", Shown);
        Lists.ShowList("builds");
        Lists.OpenList!.MakeOwnCommand.Execute(null);
        Assert.False(Lists.OpenList.List.Definition.Shared);
        Lists.OpenList.Goals[0].ToggleDoneCommand.Execute(null);
        Assert.Equal("second-run", Lists.Chosen["one"]);
        main.SelectedGame = main.Games[1];
        main.SelectedGame = main.Games[0];
        Assert.Equal("Second run", Lists.ChosenFolder!.Name);
        Assert.Equal("Aim 0 1, Alloy 0 5", Shown);
    }
}
