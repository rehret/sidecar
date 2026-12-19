using System.Diagnostics;
using Sidecar.App.Controls;
using Sidecar.App.ViewModels;
using Sidecar.Core.Apps;
using Sidecar.Core.Config;
using Sidecar.Core.Lists;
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
        main = new MainViewModel(store, new AppLauncher(new NoApps()), () => new DateTime(2026, 12, 20), new Bin()) { Dialogs = dialogs };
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

    private EntryRowViewModel Row(string title) => Lists.OpenList!.Entries.Single(e => e.Title == title);
    private static string Titles(IEnumerable<EntryRowViewModel> rows) => string.Join(" ", rows.Select(r => r.Title));
    private string Panel => string.Join(", ", Lists.Ready.Select(r => $"[{r.Title}]").Concat(Lists.Needs.Select(n => n.Name)).Concat(Lists.Plain.Select(p => p.Title)).Concat(Lists.Nice.Select(n => $"({n.Name})")));

    [Fact]
    public void Starting_a_goal_gives_the_list_sections_and_leaves_the_rest_out_of_the_panel()
    {
        var screen = Open();
        Assert.False(screen.HasSections);
        Assert.Equal("Aim, Boss: Frame, Key, Quest, (Core)", Panel);
        Row("Boss").StartCommand.Execute(null);
        Assert.Equal(("Long Boss", "Quest Trial", ""), (Titles(screen.Working), Titles(screen.Later), Titles(screen.Finished)));
        Assert.Equal("Aim, Boss: Frame, (Core)", Panel);
        Assert.Equal("Working on Boss. The other 2 are in Later", Lists.Notice);
        Assert.Equal("2 working on", Lists.Lists[0].CountText);
        Lists.UndoCommand.Execute(null);
        Assert.False(screen.HasSections);
        Assert.Equal("4 open", Lists.Lists[0].CountText);
    }

    [Fact]
    public void A_new_goal_goes_to_later_unless_it_is_started_too()
    {
        var screen = Open();
        Row("Quest").StartCommand.Execute(null);
        screen.NewTitle = "Someday";
        screen.AddEntryCommand.Execute(null);
        screen.NewTitle = "Now";
        screen.AddAndStartCommand.Execute(null);
        Assert.Equal(("Quest Now", "Long Boss Trial Someday"), (Titles(screen.Working), Titles(screen.Later)));
    }

    [Fact]
    public void With_nothing_being_worked_on_the_panel_and_home_offer_goals_to_start()
    {
        Open();
        Row("Quest").StartCommand.Execute(null);
        Row("Quest").PutInLaterCommand.Execute(null);
        Assert.True(Lists.IsIdle);
        Assert.Equal(["Long", "Boss", "Quest", "Trial"], Lists.Startable.Select(s => s.Title));
        main.GoHome();
        Assert.Null(main.Home.Top);
        Assert.Equal("What do you want to work on?", main.Home.NoGoalsHeading);
        Lists.Startable[3].StartCommand.Execute(null);
        Assert.Equal("Trial", main.Home.Top!.Title);
        Lists.ShowEverything(Lists.Track.Lists[0]);
        Assert.Equal("Aim, Boss: Frame, Key, Quest, (Core)", Panel);
    }

    [Fact]
    public void Dragging_in_a_section_moves_past_what_the_section_leaves_out()
    {
        var screen = Open();
        Row("Boss").StartCommand.Execute(null);
        Row("Quest").StartCommand.Execute(null);
        Row("Long").PutInLaterCommand.Execute(null);
        Assert.Equal(("Boss Quest", "Long Trial"), (Titles(screen.Working), Titles(screen.Later)));
        screen.ReorderLaterCommand.Execute(new Reorder(screen.Later[1], 1, 0));
        Assert.Equal(("Boss Quest", "Trial Long"), (Titles(screen.Working), Titles(screen.Later)));
        screen.Later[0].MoveUpCommand.Execute(null);   // it's the first one already
        Assert.Equal("Trial Long", Titles(screen.Later));
    }

    [Fact]
    public void A_bigger_goal_counts_what_it_includes_but_can_be_finished_without_it()
    {
        Open();
        Assert.Equal("0 of 2", Row("Boss").CountText);
        Assert.Equal("Includes Long · Needs Frame, Aim", Row("Boss").Summary);
        Row("Boss").Needs.Single().ToggleCommand.Execute(null);
        Assert.Contains("[Boss]", Panel);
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
        Row("Quest").Needs.Single().SwitchPartCommand.Execute(null);
        Assert.Contains("Quest: Key", Panel);
        Row("Quest").Needs.Single().SwitchNiceCommand.Execute(null);
        Assert.Contains("(Quest: Key)", Panel);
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
    public void Links_that_differ_in_the_name_bring_an_offer_that_gives_every_name_a_link()
    {
        var screen = Open(Linked);
        Assert.Contains("wiki.example", screen.LookupOffer);
        Assert.False(Lists.Needs.Single(n => n.Name == "Frame").HasLinks);
        Lists.UseLookupCommand.Execute(null);
        Assert.Null(screen.LookupOffer);
        Assert.Contains("url: https://wiki.example/?q={name}", Read("game.yaml"));
        Assert.Equal(new ListLink("Wiki", "https://wiki.example/?q=Frame"), Lists.Needs.Single(n => n.Name == "Frame").Links.Single());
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
    public void A_looked_up_page_is_asked_about_until_it_is_kept_and_then_opens_straight_away()
    {
        Open(Linked);
        Lists.UseLookupCommand.Execute(null);
        var alloy = Lists.Needs.Single(n => n.Name == "Dark Alloy");
        Lists.Open(alloy.Links.Single());
        var page = main.SelectedPage!;
        Assert.True(main.AsksPage);
        Assert.Equal("Is this the right page for Dark Alloy?", page.Check!.Text);
        page.Check.FindCommand.Execute(null);
        Assert.True(page.Check.IsFinding);
        page.Check.Keep("https://wiki.example/w/Dark_Alloy");
        Assert.True(main.ShowsKept);
        Assert.False(main.AsksPage);
        Lists.Open(alloy.Links.Single());
        Assert.Equal("https://wiki.example/w/Dark_Alloy", main.SelectedPage!.Url.AbsoluteUri);
        Assert.True(main.ShowsKept);
        Lists.Open(new ListLink(null, "https://other.example/"));
        Assert.Null(main.SelectedPage!.Check);
    }

    [Fact]
    public void A_finished_goal_takes_only_its_own_of_what_is_held()
    {
        Write("playthroughs/main/progress.yaml", "have:\n  - name: Core\n    amount: 5\n");
        Open("entries:\n  - title: Ship\n    needs:\n      - name: Core\n        nice: true\n        usedUp: true\n");
        Row("Ship").ToggleDoneCommand.Execute(null);
        Assert.Equal((5, "(Core)"), (Lists.Track.Have("Core"), Panel));   // in the panel until it's ticked
        Assert.False(Lists.Nice.Single().Met);
        Row("Ship").NiceNeeds.Single().ToggleCommand.Execute(null);
        Assert.Equal((4, ""), (Lists.Track.Have("Core"), Panel));
        Assert.True(Row("Ship").NiceNeeds.Single().IsMet);
        Lists.UndoCommand.Execute(null);
        Lists.Nice.Single().ToggleCommand.Execute(null);
        Assert.Equal((4, ""), (Lists.Track.Have("Core"), Panel));
    }
}
