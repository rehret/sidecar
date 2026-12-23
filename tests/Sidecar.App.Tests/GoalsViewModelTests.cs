using System.Diagnostics;
using Sidecar.App.Controls;
using Sidecar.App.Services.Dialogs;
using Sidecar.App.ViewModels;
using Sidecar.App.ViewModels.Lists;
using Sidecar.App.ViewModels.Settings;
using Sidecar.Core.Apps;
using Sidecar.Core.Config;
using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Lists.Lookups;
using Sidecar.Core.Lists.Needs;
using Sidecar.Core.Notes;

namespace Sidecar.App.Tests;

/// <summary>Goals being worked on or kept for later, what they include, and pages found by name.</summary>
public sealed partial class GoalsViewModelTests : IDisposable
{
    private sealed class NoApps : IProcessHost
    {
        public IEnumerable<RunningProcess> Running() => [];
        public void Start(ProcessStartInfo info) { }
    }

    private sealed class Bin : IRecycleBin
    {
        public void Delete(string path) => File.Delete(path);
        public void DeleteFolder(string path) => Directory.Delete(path, true);
    }

    private const string Goals = """
        entries:
          - title: Long
            needs:
              - Aim
              - name: Core
                nice: true
                usedUp: true
          - title: Boss
            includes: [Long]
            needs:
              - name: Frame
                part: true
                usedUp: true
          - title: Quest
          - title: Trial
            needs:
              - Key
        """;

    private readonly string folder = Directory.CreateTempSubdirectory("sidecar-goals").FullName;
    private readonly FakeDialogs dialogs = new();
    private readonly MainViewModel main;
    private ListsViewModel Lists => main.Lists;
    private string Game => Path.Combine(folder, "games", "one");

    public GoalsViewModelTests()
    {
        Write("game.yaml", "name: One\npages:\n  - title: A\n    url: https://x.example/a\n");
        var store = new SettingsStore(Path.Combine(folder, "settings.yaml"));
        store.SaveConfigFolder(folder);
        main = new MainViewModel(store, new AppLauncher(new NoApps()), () => new DateTime(2026, 12, 20), new Bin()) { Dialogs = dialogs.Set };
    }

    public void Dispose()
    {
        main.Notes.Dispose();
        Lists.Dispose();
        try { Directory.Delete(folder, true); } catch (IOException) { }
    }

    private void Write(string file, string text)
    {
        var path = Path.Combine([Game, .. file.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text.Replace("\r\n", "\n"));
    }

    private string Read(string file) => File.ReadAllText(Path.Combine([Game, .. file.Split('/')]));

    private ListScreenViewModel Open(string goals = Goals)
    {
        Write("lists/goals.yaml", goals);
        main.Reload(selectFolder: "one");
        Lists.ShowList("goals");
        return Lists.OpenList!;
    }

    private GoalRowViewModel Row(string title) => Lists.OpenList!.Goals.Single(e => e.Title == title);
    private static string Titles(IEnumerable<GoalRowViewModel> rows) => string.Join(" ", rows.Select(r => r.Title));
    private string Panel => string.Join(", ", Lists.Ready.Select(r => $"[{r.Title}]").Concat(Lists.Needs.Select(n => n.Name)).Concat(Lists.Plain.Select(p => p.Title)).Concat(Lists.Nice.Select(n => $"({n.Name})")));

    [Fact]
    public void Goals_in_later_stay_out_of_the_panel_until_started()
    {
        var screen = Open();
        Assert.Equal(("Long Boss Quest Trial", ""), (Titles(screen.Working), Titles(screen.Later)));
        Assert.Equal("Aim, Boss: Frame, Key, Quest, (Core)", Panel);
        foreach (var title in new[] { "Quest", "Trial" }) Row(title).PutInLaterCommand.Execute(null);
        Assert.Equal(("Long Boss", "Quest Trial", ""), (Titles(screen.Working), Titles(screen.Later), Titles(screen.Finished)));
        Assert.Equal("Aim, Boss: Frame, (Core)", Panel);
        Assert.Equal("2 working on", Lists.Lists[0].CountText);
        Row("Quest").StartCommand.Execute(null);
        Assert.Equal("Working on Quest", Lists.Notice);
        Assert.Equal("Long Boss Quest", Titles(screen.Working));
        Lists.UndoCommand.Execute(null);
        Assert.Equal("Quest Trial", Titles(screen.Later));
    }

    [Fact]
    public void A_list_with_everything_in_later_is_not_called_done()
    {
        Open();
        foreach (var title in new[] { "Long", "Boss", "Quest", "Trial" }) Row(title).PutInLaterCommand.Execute(null);
        Assert.Equal("0 working on", Lists.Lists[0].CountText);
    }

    [Fact]
    public void A_new_goal_is_worked_on_unless_it_is_added_for_later()
    {
        var screen = Open();
        screen.NewTitle = "Now";
        screen.AddGoalCommand.Execute(null);
        screen.NewTitle = "Someday";
        screen.AddForLaterCommand.Execute(null);
        Assert.Equal(("Long Boss Quest Trial Now", "Someday"), (Titles(screen.Working), Titles(screen.Later)));
    }

    [Fact]
    public void With_nothing_being_worked_on_the_panel_and_home_offer_goals_to_start()
    {
        Open();
        foreach (var title in new[] { "Long", "Boss", "Quest", "Trial" }) Row(title).PutInLaterCommand.Execute(null);
        Assert.True(Lists.IsIdle);
        Assert.Equal(["Long", "Boss", "Quest", "Trial"], Lists.Startable.Select(s => s.Title));
        main.GoHome();
        Assert.Null(main.Home.Top);
        Assert.Equal("What do you want to work on?", main.Home.NoGoalsHeading);
        Lists.Startable[3].StartCommand.Execute(null);
        Assert.Equal("Trial", main.Home.Top!.Title);
    }

    [Fact]
    public void Dragging_in_a_section_moves_past_what_the_section_leaves_out()
    {
        var screen = Open();
        Row("Long").PutInLaterCommand.Execute(null);
        Row("Trial").PutInLaterCommand.Execute(null);
        Assert.Equal(("Boss Quest", "Long Trial"), (Titles(screen.Working), Titles(screen.Later)));
        screen.ReorderLaterCommand.Execute(new Reorder(screen.Later[1], 1, 0));
        Assert.Equal(("Boss Quest", "Trial Long"), (Titles(screen.Working), Titles(screen.Later)));
        screen.Later[0].MoveUpCommand.Execute(null);   // it's the first one already
        Assert.Equal("Trial Long", Titles(screen.Later));
    }

    [Fact]
    public void A_bigger_goal_counts_what_it_includes_and_can_still_be_ticked_before_it()
    {
        Open();
        Assert.Equal("0 of 2", Row("Boss").CountText);
        Assert.Equal("Includes Long · Needs Frame, Aim", Row("Boss").Summary);
        Row("Boss").Needs.Single().ToggleCommand.Execute(null);
        Assert.DoesNotContain("[Boss]", Panel);   // not offered while Long is open
        Row("Boss").ToggleDoneCommand.Execute(null);
        Assert.True(Row("Boss").IsFinished);
        Assert.True(Row("Boss").Needs.Single().IsMet);   // it was there, though it's spent
        Assert.False(Row("Boss").Needs.Single().CanTick);
        Assert.Contains("Used 1 Boss: Frame", Lists.Notice);
        Assert.False(Row("Long").IsFinished);
    }

    [Fact]
    public void Something_nice_to_have_stays_after_finishing_until_it_is_ticked()
    {
        Open();
        Row("Long").ToggleDoneCommand.Execute(null);
        Assert.Contains("(Core)", Panel);
        Assert.Contains("Still wants Core", Row("Long").Summary);
        Lists.Nice.Single().ToggleCommand.Execute(null);
        Assert.DoesNotContain("(Core)", Panel);
        Assert.True(Row("Long").NiceNeeds.Single().IsMet);
        Assert.Contains("spent:", Read("playthroughs/main/progress.yaml"));
        Row("Long").NiceNeeds.Single().ToggleCommand.Execute(null);
        Assert.Contains("(Core)", Panel);
    }

    [Fact]
    public async Task Goals_without_cards_can_include_others_in_their_list_but_not_in_a_circle()
    {
        Open();
        dialogs.Answers.Enqueue("Quest");
        await Row("Long").IncludeCommand.ExecuteAsync(null);
        Assert.Equal(["Quest", "Trial"], dialogs.Pickable);   // not itself, and not Boss, which includes it
        Assert.Equal("Quest", Row("Long").Includes.Single().Name);
        Row("Long").Includes.Single().TakeOutCommand.Execute(null);
        Assert.False(Row("Long").HasIncludes);
    }

    [Fact]
    public async Task A_need_moves_to_another_goal_and_can_become_its_own_part()
    {
        Open();
        dialogs.Answers.Enqueue("Quest");
        await Row("Trial").Needs.Single().MoveToGoalCommand.ExecuteAsync(null);
        Assert.Null(main.StatusMessage);
        Assert.False(Row("Trial").HasNeeds);
        await EditNeed(n => n with { GoalSpecific = true });
        Assert.Contains("Quest: Key", Panel);
        await EditNeed(n => n with { Optional = true });
        Assert.Contains("(Quest: Key)", Panel);
    }

    private Task EditNeed(Func<RequirementChange, RequirementChange> edit)
    {
        dialogs.Answers.Enqueue(edit);
        return Row("Quest").Needs.Concat(Row("Quest").NiceNeeds).Single().EditCommand.ExecuteAsync(null);
    }

    private const string Theirs = "name: Theirs\nentries:\n  - title: Z\n    needs:\n      - name: Key\n        usedUp: true\n";

    [Fact]
    public async Task Only_what_was_changed_in_the_form_is_written()
    {
        // Another playthrough's own list says otherwise about the same name, and isn't what's on screen.
        Write("playthroughs/main/progress.yaml", "have: []\n");
        Write("playthroughs/second/lists/theirs.yaml", Theirs);
        Open();
        dialogs.Answers.Enqueue((Func<RequirementChange, RequirementChange>)(n => n with { Amount = 3 }));
        await Row("Trial").Needs.Single().EditCommand.ExecuteAsync(null);
        Assert.False(dialogs.Need!.Consumed);
        Assert.Equal(Theirs, Read("playthroughs/second/lists/theirs.yaml"));

        // The file changes while the form is open.
        dialogs.Answers.Enqueue((Func<RequirementChange, RequirementChange>)(n =>
        {
            Write("lists/goals.yaml", Read("lists/goals.yaml").Replace("amount: 3", "amount: 7"));
            return n with { Optional = true };
        }));
        await Row("Trial").Needs.Single().EditCommand.ExecuteAsync(null);
        Assert.Contains("amount: 7", Read("lists/goals.yaml"));

        dialogs.Answers.Enqueue((Func<RequirementChange, RequirementChange>)(n => n with { Consumed = true }));
        await Row("Trial").NiceNeeds.Single().EditCommand.ExecuteAsync(null);
        Assert.Contains("gets used up", Row("Trial").NiceNeeds.Single().Detail);
    }

    [Fact]
    public async Task A_goal_s_title_and_look_up_name_change_together()
    {
        Open();
        dialogs.Answers.Enqueue(new GoalAnswer("Journey", "The Quest"));
        await Row("Quest").EditCommand.ExecuteAsync(null);
        Assert.Contains("title: Journey", Read("lists/goals.yaml"));
        Assert.Contains("lookup: The Quest", Read("lists/goals.yaml"));
        Lists.UndoCommand.Execute(null);
        Assert.DoesNotContain("lookup: The Quest", Read("lists/goals.yaml"));
        Assert.Contains("title: Quest", Read("lists/goals.yaml"));
    }

    // ---- pages found by name ----

    private const string Linked = """
        entries:
          - title: Long
            needs:
              - name: Dark Alloy
                links: ["https://wiki.example/?q=Dark%20Alloy"]
              - name: Aim
                links: ["https://wiki.example/?q=Aim"]
              - name: Core
                links: ["https://wiki.example/?q=Core"]
              - name: Frame
              - name: Grip
                part: true
        """;

    [Fact]
    public void All_goals_open_up_and_close_at_once()
    {
        var screen = Open();
        Assert.Equal((true, false), (screen.ExpandAllCommand.CanExecute(null), screen.CollapseAllCommand.CanExecute(null)));
        Row("Boss").IsOpen = true;
        Assert.Equal((true, true), (screen.ExpandAllCommand.CanExecute(null), screen.CollapseAllCommand.CanExecute(null)));
        screen.ExpandAllCommand.Execute(null);
        Assert.All(screen.Goals, e => Assert.True(e.IsOpen));
        Assert.False(screen.ExpandAllCommand.CanExecute(null));
        screen.CollapseAllCommand.Execute(null);
        Assert.All(screen.Goals, e => Assert.False(e.IsOpen));
    }

    [Fact]
    public void Links_found_by_name_go_by_the_name_their_site_was_given()
    {
        Write("game.yaml", "name: One\nlookup:\n  - name: one.market\n    url: https://one.market/{name}\n  - name: One Wiki (new)\n    url: https://wiki.example/{name}\n");
        Open();
        Lists.Start(Lists.OpenList!.List.Definition, "Trial");
        string[] names = ["one.market", "One Wiki (new)"];
        Assert.Equal(names, main.Home.Top!.Links.Select(l => l.Name));
        Assert.Equal(names, main.Home.Top.Needs.Single().Links.Select(l => l.Name));
        Assert.Equal(names, Row("Trial").Found.Select(l => l.Name));
    }

    [Fact]
    public void Links_that_differ_in_the_name_bring_an_offer_that_gives_every_name_a_link()
    {
        var screen = Open(Linked);
        Assert.Contains("wiki.example", screen.LookupOffer);
        Assert.False(Lists.Needs.Single(n => n.Name == "Frame").HasLinks);
        Lists.UseLookupCommand.Execute(null);
        Assert.Null(screen.LookupOffer);
        Assert.Contains("url: https://wiki.example/?q={name}", Read("game.yaml"));
        Assert.Equal(("Wiki", "https://wiki.example/?q=Frame"), Lists.Needs.Single(n => n.Name == "Frame").Links.Single() is var l ? (l.Title, l.Url) : default);
        Assert.Equal("https://wiki.example/?q=Long", Lists.Needs.Single(n => n.Name == "Long: Grip").Links.Single().Url);
        Assert.Equal("Wiki", Row("Long").Found.Single().Name);
    }

    [Fact]
    public void Turning_the_offer_down_is_remembered()
    {
        var screen = Open(Linked);
        Lists.DeclineLookupCommand.Execute(null);
        Assert.Null(screen.LookupOffer);
        Assert.Contains("one", Lists.NoLookup);
    }

    [Fact]
    public void A_looked_up_page_just_opens_and_can_be_replaced_when_it_is_wrong()
    {
        Open(Linked);
        Lists.UseLookupCommand.Execute(null);
        var alloy = Lists.Needs.Single(n => n.Name == "Dark Alloy");
        Lists.Open(alloy.Links.Single());
        var page = main.SelectedPage!;
        Assert.Equal((false, true), (main.AsksPage, main.CanFixPage));
        page.Check!.FindCommand.Execute(null);
        Assert.Equal((true, false), (main.AsksPage, main.CanFixPage));
        page.Check.CancelCommand.Execute(null);
        Assert.False(main.AsksPage);
        page.Check.FindCommand.Execute(null);
        page.Check.Keep("https://wiki.example/w/Dark_Alloy");
        Assert.Equal((false, true), (main.AsksPage, main.CanFixPage));
        Lists.Open(alloy.Links.Single());
        Assert.Equal("https://wiki.example/w/Dark_Alloy", main.SelectedPage!.Url.AbsoluteUri);
        Lists.Open(new ListLink(null, "https://other.example/"));
        Assert.Null(main.SelectedPage!.Check);
        // Straight from the link, to a page on another site.
        Lists.ShowList("goals");
        Row("Long").Found.Single().FixCommand.Execute(null);
        Assert.True(main.AsksPage);
        main.SelectedPage!.Check!.Keep("https://other.example/long");
        Assert.Equal("https://other.example/long", Lists.GoalLinks(Lists.Playthrough.Lists.Single().Definition.Goals[0]).Single().Url);
        Assert.Contains("site: Wiki", Read("terms.yaml"));
    }

    [Fact]
    public async Task A_picked_search_box_gives_goals_and_needs_a_link_beside_their_own()
    {
        Open("entries:\n  - title: Long\n    links: [https://builds.example/long]\n    needs: [Core]\n");
        await Lists.UseSearch("""{"Form":"https://wiki.example/index.php?search={name}&title=Special%3ASearch","Text":"","At":"https://wiki.example/"}""");
        Assert.Contains("wiki.example", main.StatusMessage);
        Assert.Equal("Wiki", Row("Long").Found.Single().Name);
        Assert.Single(Row("Long").Links);
        Assert.Equal("https://wiki.example/index.php?search=Core&title=Special%3ASearch", Lists.Needs.Single().Links.Single().Url);
        // No form, but the results have the word in their address. Another wiki gets another name.
        await Lists.UseSearch("""{"Form":null,"Text":"some word","At":"https://wiki.fans.example/find?q=some+word"}""");
        Assert.Equal(["Wiki", "wiki.fans.example"], Row("Long").Found.Select(f => f.Name));
        // The same site again replaces it, under the name it was given.
        Write("game.yaml", Read("game.yaml").Replace("name: Wiki", "name: Codex"));
        Lists.Reload();
        await Lists.UseSearch("""{"Form":"https://wiki.example/?s={name}","Text":"","At":"https://wiki.example/"}""");
        Assert.Equal(["https://wiki.example/?s=Core", "https://wiki.fans.example/find?q=Core"], Lists.Needs.Single().Links.Select(l => l.Url));
        Assert.Equal("Codex", Row("Long").Found[0].Name);
        var before = Read("game.yaml");
        await Lists.UseSearch("""{"Form":null,"Text":"x1","At":"https://app.example/"}""");
        await Lists.UseSearch("");
        Assert.Contains("can't tell", main.StatusMessage);
        Assert.Equal(before, Read("game.yaml"));
    }

    [Theory]
    [InlineData("https://s.example/items/19019/dark-alloy", "Dark Alloy")]
    [InlineData("https://s.example/search-results?query=dark%20alloy", "Search Results")]
    [InlineData("https://s.example/rare-items/", "Rare Items")]
    public async Task What_a_heading_tells_is_only_used_when_the_player_agrees(string at, string heading)
    {
        Open("entries:\n  - title: Long Bow\n");
        dialogs.Answers.Enqueue(false);
        dialogs.Answers.Enqueue(null);
        await Lists.UseSearch(System.Text.Json.JsonSerializer.Serialize(new { Form = (string?)null, Text = "", At = at, Heading = heading }));
        Assert.Empty(dialogs.Answers);
        Assert.DoesNotContain("lookup", Read("game.yaml"));
    }

    [Fact]
    public async Task A_number_in_the_address_is_asked_about_also_after_a_search()
    {
        Open("entries:\n  - title: Long Bow\n");
        dialogs.Answers.Enqueue(false);
        dialogs.Answers.Enqueue(null);
        await Lists.UseSearch("""{"Form":null,"Text":"Dark Alloy","At":"https://s.example/item=19019/dark-alloy","Heading":""}""");
        Assert.Empty(dialogs.Answers);
        Assert.DoesNotContain("lookup", Read("game.yaml"));
    }

    [Fact]
    public async Task Copying_leaves_the_way_back_from_the_last_change()
    {
        Write("lists/else.yaml", "name: Else\n");
        Open("entries:\n  - title: Long\n  - title: Short\n");
        dialogs.Answers.Enqueue("Else");
        await Row("Long").MoveToListCommand.ExecuteAsync(null);
        Row("Short").CopyNameCommand.Execute(null);
        Lists.CopyAddress("https://a.example/");
        Assert.True(Lists.CanUndo);
        Assert.Contains("Else", Lists.Notice);
    }

    [Fact]
    public async Task An_open_goal_stays_open_in_a_list_with_sections_and_what_was_left_there_does_not_count()
    {
        Write("lists/else.yaml", "name: Else\nentries:\n  - title: Other\n");
        Write("playthroughs/main/progress.yaml", "entries:\n  - list: else\n    title: Other\n    place: working\n  - list: else\n    title: Long\n    place: finished\n");
        Open("entries:\n  - title: Long\n");
        dialogs.Answers.Enqueue("Else");
        await Row("Long").MoveToListCommand.ExecuteAsync(null);
        Assert.Contains(Lists.Plain, p => p.Title == "Long");
    }

    [Fact]
    public async Task An_address_found_by_name_can_be_typed_and_given_back()
    {
        Write("game.yaml", "name: One\nlookup:\n  - name: Wiki\n    url: https://wiki.example/?s={name}\n");
        Open("entries:\n  - title: Long\n    links: [https://builds.example/long]\n");
        Assert.True(Row("Long").Found.Single().CanEdit);
        dialogs.Answers.Enqueue("https://wiki.example/w/Long_(Bow)");
        await Row("Long").Found.Single().EditCommand.ExecuteAsync(null);
        Assert.Equal("https://wiki.example/w/Long_(Bow)", Row("Long").Found.Single().Url);
        dialogs.Answers.Enqueue("nowhere");
        await Row("Long").Found.Single().EditCommand.ExecuteAsync(null);
        Assert.Equal("https://wiki.example/w/Long_(Bow)", Row("Long").Found.Single().Url);
        dialogs.Answers.Enqueue("");
        await Row("Long").Found.Single().EditCommand.ExecuteAsync(null);
        Assert.Equal("https://wiki.example/?s=Long", Row("Long").Found.Single().Url);
        var opened = new List<Uri>();
        Lists.OpenOutside = opened.Add;
        Row("Long").Links.Single().OpenInBrowserCommand.Execute(null);
        Row("Long").Found.Single().OpenInBrowserCommand.Execute(null);
        Assert.Equal(["https://builds.example/long", "https://wiki.example/?s=Long"], opened.Select(u => u.AbsoluteUri));
    }

    [Fact]
    public async Task A_goal_is_moved_to_a_list_picked_by_name_and_back_with_undo()
    {
        Write("lists/else.yaml", "name: Else\n");
        Open("entries:\n  - title: Long\n  - title: Short\n");
        dialogs.Answers.Enqueue("Else");
        await Row("Long").MoveToListCommand.ExecuteAsync(null);
        Assert.Equal(["Else"], dialogs.Pickable);
        Assert.Equal("Short", Titles(Lists.OpenList!.Goals));
        Assert.Contains("title: Long", Read("lists/else.yaml"));
        Lists.UndoCommand.Execute(null);
        Assert.Equal("Long Short", Titles(Lists.OpenList!.Goals));
    }

    [Fact]
    public async Task Search_offers_the_sites_that_names_are_looked_up_at_after_what_it_found()
    {
        Write("game.yaml", "name: One\nlookup:\n  - name: Wiki\n    url: https://wiki.example/?s={name}\n  - name: Shop\n    url: https://shop.example/items/{some_name}\n");
        Open("entries:\n  - title: Long Bow\n");
        var search = main.NewSearch();
        await search.Reading;
        Assert.Empty(search.Rows);
        search.Query = "long bow";
        Assert.Equal(["Long Bow", "Look up \"long bow\" on Wiki", "Look up \"long bow\" on Shop"], search.Rows.Select(r => r.Text));
        Assert.Equal("Long Bow", search.Highlighted!.Text);
        Assert.Null(search.Hint);
        search.Query = "dark alloy";
        Assert.Equal(2, search.Rows.Count);
        Assert.Contains("Nothing in Sidecar", search.Hint);
        search.MoveHighlight(1);
        Assert.True(search.Open());
        Assert.Equal("https://shop.example/items/dark_alloy", main.SelectedPage!.Url.AbsoluteUri);
        Assert.False(main.CanFixPage);   // a search isn't a goal's page
    }

    [Fact]
    public async Task A_page_about_one_thing_shows_how_its_site_writes_names()
    {
        Open("entries:\n  - title: Long Bow\n    needs: [Dark Alloy]\n");
        // The box was emptied by picking something, but the page says what it's about.
        dialogs.Answers.Enqueue(true);
        await Lists.UseSearch("""{"Form":null,"Text":"","At":"https://shop.example/items/some_thing","Heading":"Some Thing"}""");
        Assert.Contains("url: https://shop.example/items/{some_name}", Read("game.yaml"));
        Assert.Equal("https://shop.example/items/dark_alloy", Lists.Needs.Single().Links.Single().Url);
        Assert.Equal("https://shop.example/items/long_bow", Row("Long Bow").Found.Single().Url);
        // A heading that says something else: asked, and called off first.
        const string Other = """{"Form":null,"Text":"","At":"https://other.example/Some-Thing","Heading":"Buy and sell"}""";
        var before = Read("game.yaml");
        dialogs.Answers.Enqueue(null);
        await Lists.UseSearch(Other);
        dialogs.Answers.Enqueue("Else");
        await Lists.UseSearch(Other);
        Assert.Contains("isn't in this page's address", main.StatusMessage);
        Assert.Equal(before, Read("game.yaml"));
        dialogs.Answers.Enqueue("some thing");
        dialogs.Answers.Enqueue(true);
        await Lists.UseSearch(Other);
        Assert.Equal("https://other.example/Dark-Alloy", Lists.Needs.Single().Links[1].Url);
        await Lists.UseSearch("""{"Form":null,"Text":"","At":"https://third.example/items/thing","Heading":"Thing"}""");
        Assert.Contains("one word", main.StatusMessage);
        Assert.DoesNotContain("third", Read("game.yaml"));
    }

    [Fact]
    public void Fixing_a_page_changes_only_that_name_at_that_site()
    {
        Write("game.yaml", "name: One\nlookup:\n  - name: Wiki\n    url: https://w.example/?s={name}\n  - name: Builds\n    url: https://w.example/builds?q={name}\n");
        Write("terms.yaml", "terms:\n  - name: Dante\n    url: https://w.example/p/Frames\n  - name: Loki\n    url: https://w.example/p/Frames\n");
        Open("entries:\n  - title: Loki\n  - title: Dante\n");
        string[] Of(int at) => Lists.GoalLinks(Lists.Playthrough.Lists.Single().Definition.Goals[at]).Select(l => l.Url).ToArray();
        void Fix(string name, string site, string url)
        {
            Lists.ShowList("goals");
            Row(name).Found.Single(f => f.Name == site).FixCommand.Execute(null);
            main.SelectedPage!.Check!.Keep(url);
        }
        Fix("Loki", "Wiki", "https://w.example/p/Loki");
        Fix("Loki", "Builds", "https://w.example/builds/loki-1");
        Assert.Equal(["https://w.example/p/Loki", "https://w.example/builds/loki-1"], Of(0));
        Assert.Equal(["https://w.example/p/Frames", "https://w.example/builds?q=Dante"], Of(1));
        Fix("Loki", "Wiki", "https://w.example/builds/loki-1");   // the same page for both
        Fix("Loki", "Wiki", "https://w.example/p/Loki");
        Assert.Equal(["https://w.example/p/Loki", "https://w.example/builds/loki-1"], Of(0));
    }

    [Fact]
    public async Task Changing_the_sites_leaves_the_other_lines_in_the_file_alone()
    {
        const string Wiki = "  # main wiki\n  - name: Wiki\n    url: https://wiki.example/?s={name}\n", Broken = "  # fix me\n  - name: Typo\n    url: https://typo.example/\n", Fans = "  # fans\n  - name: Fans\n    url: https://fans.example/?q={name}\n    mine: yes\n";
        Write("game.yaml", "name: One\nlookup:\n" + Broken + Wiki + Fans);
        Open("entries:\n  - title: Long\n");
        string Sites() => Read("game.yaml").Replace("\r\n", "\n").Split("lookup:\n")[1];
        Screen().ReorderCommand.Execute(new Reorder(Screen().Rows[2], 2, 1));
        Assert.Equal(Broken + Fans + Wiki, Sites());
        dialogs.Answers.Enqueue(true);
        await Screen().RemoveCommand.ExecuteAsync(Site("Wiki"));
        await EditSite("Fans", "Fans", "https://fans.example/find/{name}");
        Assert.Equal(Broken + Fans.Replace("?q=", "find/"), Sites());
        await Lists.UseSearch("""{"Form":"https://new.example/?s={name}","Text":"","At":"https://new.example/"}""");
        Assert.StartsWith(Broken + Fans.Replace("?q=", "find/") + "  - name: new.example\n", Sites());
    }

    [Fact]
    public async Task A_site_gets_another_name_and_the_pages_kept_for_it_follow()
    {
        Write("game.yaml", "name: One\nlookup:\n  - name: Wiki # main\n    url: https://wiki.example/?s={name}\n  - url: https://shop.example/items/{some_name}\n");
        Write("terms.yaml", "terms:\n  - name: Long Bow\n    url: https://else.example/bow\n    site: Wiki\n  - name: Long Bow\n    url: https://else.example/buy\n    site: shop.example\n");
        Open("entries:\n  - title: Long Bow\n");
        await EditSite("Wiki", "Market", "https://wiki.example/?s={name}");
        await EditSite("shop.example", "Wiki", "https://shop.example/items/{some_name}");
        Assert.Equal([("Market", "https://else.example/bow"), ("Wiki", "https://else.example/buy")], Row("Long Bow").Found.Select(f => (f.Name, f.Url)));
        Assert.Contains("# main", Read("game.yaml"));
        var settings = new SettingsViewModel(main.SettingsStore, "one") { Questions = dialogs, FilePickers = dialogs, SettingsDialogs = dialogs };
        Assert.Equal(["Market", "Wiki"], settings.Sites.Rows.Select(r => r.Name));
        dialogs.Answers.Enqueue(("", "https://wiki.example/find/{name}", ""));   // no name: it keeps the one it has
        await settings.Sites.EditCommand.ExecuteAsync(settings.Sites.Rows[0]);
        Assert.Null(settings.Error);
        Assert.Equal([("Market", "https://wiki.example/find/{name}"), ("Wiki", "https://shop.example/items/{some_name}")], settings.Sites.Rows.Select(r => (r.Name, r.Address)));
    }

    private const string WikiSite = "https://w.example/?s={name}", BuildsSite = "https://w.example/builds?q={name}", ShopSite = "https://shop.example/{name}";

    private SitesViewModel Screen() { Lists.Sites.Refresh(); return Lists.Sites; }
    private SiteRowViewModel Site(string name) => Lists.Sites.Rows.Single(r => r.Name == name);

    private async Task EditSite(string which, string name, string address)
    {
        dialogs.Answers.Enqueue((name, address, ""));
        var screen = Screen();
        await screen.EditCommand.ExecuteAsync(Site(which));
    }

    private void WriteSites(params (string Name, string Url)[] sites)
    {
        Write("game.yaml", "name: One\nlookup:\n" + string.Concat(sites.Select(s => $"  # about {s.Name}\n  - name: {s.Name}\n    url: {s.Url}\n    mine: 1\n")));
        Write("terms.yaml", "terms:\n" + string.Concat(sites.Select(s => $"  - name: Bow\n    url: https://kept.example/{s.Name}\n    site: {s.Name}\n")));
        Open("entries:\n  - title: Bow\n");
    }

    private string BowLinks() => string.Join("|", Row("Bow").Found.Select(f => $"{f.Name}={f.Url}"));

    [Fact]
    public async Task Kept_pages_stay_with_their_site_when_the_sites_change()
    {
        WriteSites(("Wiki", WikiSite));
        dialogs.Answers.Enqueue(("Builds", BuildsSite, ""));
        await Screen().AddCommand.ExecuteAsync(null);   // at the same host, and it takes nothing from the first
        Assert.Equal("Wiki=https://kept.example/Wiki|Builds=https://w.example/builds?q=Bow", BowLinks());

        // Another name and another address at once is still the same site.
        await EditSite("Wiki", "Main", "https://moved.example/{name}");
        Assert.Equal("Main=https://kept.example/Wiki|Builds=https://w.example/builds?q=Bow", BowLinks());
        Assert.Contains("# about Wiki\n  - name: Main\n    url: https://moved.example/{name}\n    mine: 1", Read("game.yaml").Replace("\r\n", "\n"));

        Screen().ReorderCommand.Execute(new Reorder(Site("Builds"), 1, 0));
        Assert.Equal("Builds=https://w.example/builds?q=Bow|Main=https://kept.example/Wiki", BowLinks());
    }

    [Fact]
    public void A_site_that_takes_the_name_of_a_removed_one_does_not_get_its_pages()
    {
        WriteSites(("Wiki", WikiSite), ("Shop", ShopSite));
        var game = GameLibrary.LoadGame(Path.Combine(folder, "games", "one"));
        LookupSites.Change(new GameEditor(folder), game, Assert.IsType<ReadableGame>(game).Config.Lookup, [new LookupConfig { Name = "Wiki", Url = ShopSite }], [1]);
        Lists.Reload();
        Lists.ShowList("goals");
        Assert.Equal("Wiki=https://kept.example/Shop", BowLinks());
        Assert.Contains("site: w.example", Read("terms.yaml"));
    }

    private const string SameHost = "https://w.example/{some_name}";

    private void WriteKept(string page, params (string Name, string Url)[] sites)
    {
        WriteSites(sites);
        Write("terms.yaml", $"terms:\n  - name: Bow\n    url: {page}\n");
        Lists.Reload();
        Lists.ShowList("goals");
    }

    [Fact]
    public async Task A_page_whose_address_shows_its_site_stays_with_it_too()
    {
        WriteKept("https://w.example/Bow_(item)", ("Wiki", SameHost), ("Search", WikiSite));
        Screen().ReorderCommand.Execute(new Reorder(Site("Wiki"), 0, 1));
        Assert.Equal("Search=https://w.example/?s=Bow|Wiki=https://w.example/Bow_(item)", BowLinks());

        WriteKept("https://w.example/Bow_(item)", ("Shop", ShopSite), ("Wiki", SameHost));
        await EditSite("Wiki", "Wiki", "https://moved.example/{name}");
        Assert.Equal("Shop=https://shop.example/Bow|Wiki=https://w.example/Bow_(item)", BowLinks());
    }

    [Fact]
    public async Task The_pages_of_a_removed_site_wait_for_it_and_go_to_no_other()
    {
        WriteSites(("Shop", ShopSite), ("Wiki", "https://old.wiki.example/{name}"));
        dialogs.Answers.Enqueue(true);
        await Screen().RemoveCommand.ExecuteAsync(Site("Wiki"));
        Assert.Equal("Shop=https://kept.example/Shop", BowLinks());
        dialogs.Answers.Enqueue(("", "https://new.wiki.example/{name}", ""));
        await Screen().AddCommand.ExecuteAsync(null);
        Assert.Equal("Shop=https://kept.example/Shop|Wiki=https://new.wiki.example/Bow", BowLinks());
        dialogs.Answers.Enqueue(("Old wiki", "https://old.wiki.example/?s={name}", ""));
        await Screen().AddCommand.ExecuteAsync(null);
        Assert.EndsWith("|Old wiki=https://kept.example/Wiki", BowLinks());
    }

    [Fact]
    public async Task Sites_that_changed_outside_while_their_screen_was_open_are_left_alone()
    {
        WriteSites(("Wiki", WikiSite), ("Shop", ShopSite));
        var screen = Screen();
        Write("game.yaml", $"name: One\nlookup:\n  - name: Shop\n    url: {ShopSite}\n");
        Lists.Reload();
        var (before, terms) = (Read("game.yaml"), Read("terms.yaml"));
        dialogs.Answers.Enqueue(true);
        await screen.RemoveCommand.ExecuteAsync(screen.Rows[1]);
        Assert.Equal((before, terms), (Read("game.yaml"), Read("terms.yaml")));
        Assert.Contains("changed outside", main.StatusMessage);
        Assert.Equal(["Shop"], screen.Rows.Select(r => r.Name));
    }

    [Fact]
    public async Task A_name_another_site_has_is_refused_and_a_page_from_before_a_rename_changes_nothing()
    {
        Write("game.yaml", $"name: One\nlookup:\n  - name: Wiki\n    url: {WikiSite}\n  - name: Shop\n    url: {ShopSite}\n");
        Write("terms.yaml", "terms:\n  - name: Bow\n    url: https://kept.example/Wiki\n    site: Wiki\n");
        Open("entries:\n  - title: Bow\n");
        var before = Read("game.yaml");
        await EditSite("Shop", "wiki", ShopSite);
        Assert.Contains("Another site is called", dialogs.Site!.Problem);
        Assert.Equal(before, Read("game.yaml"));
        Row("Bow").Found[1].FixCommand.Execute(null);
        var page = main.SelectedPage!;
        await EditSite("Shop", "Store", ShopSite);
        var terms = Read("terms.yaml");
        page.Check!.Keep("https://shop.example/right");
        Assert.Equal(terms, Read("terms.yaml"));
        Assert.Contains("Shop isn't one of", main.StatusMessage);
        // A search that's there already, picked again at a host with two of them.
        await EditSite("Store", "Builds", BuildsSite);
        before = Read("game.yaml");
        await Lists.UseSearch($$"""{"Form":"{{BuildsSite}}","Text":"","At":"https://w.example/"}""");
        Assert.Equal(before, Read("game.yaml"));
    }

    [Theory]
    [InlineData("https://w.example/?s={name}", "", "https://w.example/?s={name}", null)]
    [InlineData("w.example/items/{some_name}", "", "https://w.example/items/{some_name}", null)]
    // An ordinary page, and what it's about.
    [InlineData("https://w.example/wiki/Long_Bow", "Long Bow", "https://w.example/wiki/{Some_Name}", null)]
    [InlineData("https://w.example/wiki/Long_Bow", "", null, "Type the name that page is about.")]
    [InlineData("https://w.example/wiki/Long_Bow", "Sword", null, "That name isn't in this address")]
    [InlineData("https://w.example/wiki/Bow", "Bow", null, "One word doesn't show")]
    [InlineData("https://w.example/{name}/{name}", "", null, "The name goes in one place")]
    [InlineData("nonsense", "", null, "That isn't a web address.")]
    [InlineData("", "", null, "Type or paste an address first.")]
    [InlineData("https://taken.example/{name}", "", null, "Taken has this address already.")]
    public void A_site_can_be_given_as_one_of_its_pages(string address, string about, string? url, string? missing)
    {
        var form = new SiteFormViewModel(null, [new LookupConfig { Name = "Taken", Url = "https://taken.example/{name}" }], "Night Route") { Address = address, About = about };
        Assert.Equal(url, form.Site?.Url);
        if (missing is null) Assert.Null(form.Missing); else Assert.StartsWith(missing, form.Missing);
        if (url is not null) Assert.Contains("\"Night Route\" opens https://w.example/", form.Example);
    }

    [Fact]
    public async Task A_link_is_copied_or_moved_to_a_goal_picked_by_name()
    {
        Open("entries:\n  - title: One\n    links:\n      - https://x.example/1\n  - title: zeta\n  - title: Beta\n");
        dialogs.Answers.Enqueue("Beta");
        await Row("One").Links.Single().CopyToCommand.ExecuteAsync(null);
        Assert.Equal(["Beta", "zeta"], dialogs.Pickable);
        Assert.Equal((1, 1), (Row("One").Links.Count, Row("Beta").Links.Count));
        dialogs.Answers.Enqueue("zeta");
        await Row("One").Links.Single().MoveToCommand.ExecuteAsync(null);
        Assert.Equal((0, 1), (Row("One").Links.Count, Row("zeta").Links.Count));
        Lists.UndoCommand.Execute(null);
        Assert.Equal((1, 0), (Row("One").Links.Count, Row("zeta").Links.Count));
        string? copied = null;
        Lists.CopyText = text => copied = text;
        Row("One").Links.Single().CopyCommand.Execute(null);
        Assert.Equal("https://x.example/1", copied);
    }

    [Fact]
    public void A_goal_waits_for_what_it_includes()
    {
        Write("playthroughs/main/progress.yaml", "have:\n  - Aim\n");
        Open("entries:\n  - title: Big\n    includes: [Small]\n    needs: [Aim]\n  - title: Small\n    needs: [Core]\n");
        Assert.Empty(Lists.Ready);
        Lists.Needs.Single(n => n.Name == "Core").ToggleCommand.Execute(null);
        Assert.Equal("Small", Lists.Ready.Single().Title);
        Assert.Contains("Waiting for Small", Row("Big").Summary);
        Lists.Ready.Single().FinishCommand.Execute(null);
        Assert.Equal("Big", Lists.Ready.Single().Title);
        Assert.Contains("Has everything", Row("Big").Summary);
    }

    [Fact]
    public void A_finished_goal_takes_only_its_own_of_what_is_held()
    {
        Write("playthroughs/main/progress.yaml", "have:\n  - name: Core\n    amount: 5\n");
        Open("entries:\n  - title: Ship\n    needs:\n      - name: Core\n        nice: true\n        usedUp: true\n");
        Row("Ship").ToggleDoneCommand.Execute(null);
        Assert.Equal((5, "(Core)"), (Lists.Playthrough.GetAmountHeld("Core"), Panel));   // in the panel until it's ticked
        Assert.False(Lists.Nice.Single().Met);
        Row("Ship").NiceNeeds.Single().ToggleCommand.Execute(null);
        Assert.Equal((4, ""), (Lists.Playthrough.GetAmountHeld("Core"), Panel));
        Assert.True(Row("Ship").NiceNeeds.Single().IsMet);
        Lists.UndoCommand.Execute(null);
        Lists.Nice.Single().ToggleCommand.Execute(null);
        Assert.Equal((4, ""), (Lists.Playthrough.GetAmountHeld("Core"), Panel));
    }
}
