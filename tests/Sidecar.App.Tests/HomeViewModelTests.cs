using System.Diagnostics;
using Sidecar.App.ViewModels;
using Sidecar.Core.Apps;
using Sidecar.Core.Config;
using Sidecar.Core.Journals;
using Sidecar.Core.Lists;

namespace Sidecar.App.Tests;

public sealed class HomeViewModelTests : IDisposable
{
    private sealed class Host : IProcessHost
    {
        public int Starts;
        public IEnumerable<RunningProcess> Running() => [new("on", @"C:\on.exe")];
        public void Start(ProcessStartInfo info) => Starts++;
    }

    private const string Goals = """
        name: Goals
        entries:
          - title: Read up
          - title: Armor
            needs:
              - name: Ore
                amount: 8
              - Plans
          - title: Last area
            links:
              - title: Guide
                url: https://g.example/
            needs:
              - North key
              - name: South key
                links:
                  - title: South map
                    url: https://m.example/south

        """;

    private readonly string folder = Directory.CreateTempSubdirectory("sidecar-home").FullName;
    private readonly FakeDialogs dialogs = new();
    private readonly Host host = new();
    private readonly MainViewModel main;
    private DateTime now = new(2026, 12, 14, 20, 0, 0);   // a Monday
    private HomeViewModel Home => main.Home;
    private ListsViewModel Lists => main.Lists;

    public HomeViewModelTests()
    {
        foreach (var name in new[] { "one", "two" })
            Write(name, "game.yaml", $"name: {name}\npages:\n  - title: Wiki\n    url: https://w.example/start\n  - title: B\n    url: https://b.example/\n" + (name == "one" ? "apps:\n  - name: On\n    path: C:\\on.exe\n  - name: Off\n    path: C:\\off.exe\n" : ""));
        Write("one", "lists/goals.yaml", Goals);
        var store = new SettingsStore(Path.Combine(folder, "settings.yaml"));
        store.SaveConfigFolder(folder);
        main = new MainViewModel(store, new AppLauncher(host), () => now) { Dialogs = dialogs };
        main.Reload(selectFolder: "one");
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

    private void At(int day, int hour)
    {
        now = new DateTime(2026, 12, day, hour, 0, 0);
        main.GoHome();
    }

    private void SaveBox(JournalBoxViewModel box, string happened, string next = "")
    {
        (box.Happened, box.Next) = (happened, next);
        box.SaveCommand.Execute(null);
    }

    private IReadOnlyList<JournalEntry> Saved => new JournalFile(Path.Combine(folder, "games", "one"), "main").Load().Entries;

    [Fact]
    public void A_game_opens_on_home_without_opening_a_page_and_every_way_back_works()
    {
        Assert.True(main.ShowsHome);
        Assert.Null(main.SelectedPage);
        Assert.False(Home.HasLast);
        Assert.True(Home.ShowsNowBox);
        main.SelectedPage = main.Pages[1];
        Assert.True(main.ShowsPage && main.ShowsPageBar);
        main.GoHomeCommand.Execute(null);
        Assert.Same(main.Pages[1], main.SelectedPage);   // still loaded
        main.ShowPage();
        Assert.True(main.ShowsPage);
        Lists.ShowList("goals");
        main.GoHome();
        Assert.True(main.ShowsHome && !Lists.IsListOpen);
        main.SelectedGame = main.Games[1];
        Assert.True(main.ShowsHome);
        Assert.Null(main.SelectedPage);
        Lists.Open(new ListLink("Link", "https://l.example/"));
        Assert.True(main.ShowsPage);
        main.CloseLinked();
        Assert.True(main.ShowsHome);
    }

    [Fact]
    public void Nothing_written_tells_what_is_known_and_the_box_is_about_that_session()
    {
        main.SelectedPage = main.Pages[0];
        main.SelectedPage!.Current = new Uri("https://w.example/boss");
        Lists.SetHave(Lists.Track.Needs().Single(n => n.Name == "Ore"), 3);
        Lists.Finish(Lists.Track.Lists[0], "Read up");

        At(18, 19);
        Assert.Equal("Last played Monday, 4 days ago", Home.Played);
        Assert.Equal("You finished Read up, got Ore, and had Wiki open.", Home.Recap);
        Assert.True(Home.ShowsLastBox && !Home.ShowsNowBox);
        main.OpenPage(main.Pages[1]);   // starts Friday's session
        main.GoHome();
        Assert.Equal("Last played Monday, 4 days ago", Home.Played);
        Assert.True(Home.ShowsLastBox && Home.ShowsNowBox);

        SaveBox(Home.LastBox, "Beat the boss", "Go north");
        Assert.Equal(new JournalEntry(new DateOnly(2026, 12, 14), "Beat the boss", "Go north"), Assert.Single(Saved));
        Assert.Equal("Beat the boss", Home.Latest!.Happened);
        Assert.False(Home.ShowsLastBox);
        Assert.Null(Home.LastBox.Draft);

        Home.OpenLastPageCommand.Execute(null);
        Assert.Same(main.Pages[0], main.SelectedPage);
        Assert.Equal("https://w.example/boss", main.SelectedPage!.Current.AbsoluteUri);
    }

    [Fact]
    public void Writing_when_stopping_covers_the_session_also_past_midnight()
    {
        At(14, 23);
        main.SelectedPage = main.Pages[0];
        At(15, 1);
        SaveBox(Home.NowBox, "Late one");
        Assert.Equal(new DateOnly(2026, 12, 14), Saved[0].Date);
        At(15, 20);
        Assert.Equal("Late one", Home.Latest!.Happened);
        main.ShowPage();
        At(16, 20);                      // the evening of the 15th has nothing written
        Assert.Null(Home.Latest);
        Assert.Equal("You had Wiki open.", Home.Recap);
        Assert.Equal("Late one", Home.Earlier.Single().Happened);
    }

    [Fact]
    public void Writing_without_opening_anything_counts_as_playing()
    {
        SaveBox(Home.NowBox, "Only wrote");
        main.SelectedPage = main.Pages[0];   // the same evening
        At(16, 20);
        Assert.Equal("Last played Monday, 2 days ago", Home.Played);
        Assert.Equal("Only wrote", Home.Latest!.Happened);
        Assert.False(Home.ShowsLastBox);
    }

    [Fact]
    public void Entries_can_be_changed_and_deleted_with_undo_that_ends_with_the_game()
    {
        SaveBox(Home.NowBox, "One");
        SaveBox(Home.NowBox, "Two", "Then three");
        Assert.Equal(["Two", "One"], Saved.Select(e => e.Happened));
        Home.Earlier[0].DeleteCommand.Execute(null);
        Assert.Single(Saved);
        Home.UndoCommand.Execute(null);
        Assert.Equal(["Two", "One"], Saved.Select(e => e.Happened));
        Assert.Null(Home.Notice);

        dialogs.Answers.Enqueue(("Two!", ""));
        Home.Latest!.EditCommand.Execute(null);
        Assert.Equal(("Two!", false), (Home.Latest.Happened, Home.Latest.HasNext));
        main.SelectedGame = main.Games[1];
        Assert.Null(Home.Notice);
        Home.UndoCommand.Execute(null);
        Assert.Equal("Two!", Saved[0].Happened);
        Assert.Null(main.StatusMessage);
    }

    [Fact]
    public void What_is_typed_is_kept_per_game_until_saved_and_moves_to_last_time()
    {
        main.SelectedPage = main.Pages[0];
        main.GoHome();
        Home.NowBox.Happened = "Half a tho";
        main.SelectedGame = main.Games[1];
        Assert.Equal("", Home.NowBox.Happened);
        main.SelectedGame = main.Games[0];
        Assert.Equal("Half a tho", Home.NowBox.Happened);
        At(16, 20);
        Assert.Equal(("Half a tho", ""), (Home.LastBox.Happened, Home.NowBox.Happened));
        Assert.Equal("Half a tho", main.Plays.Records["one/main"].LastDraft!.Happened);
    }

    [Fact]
    public void Goals_come_closest_first_and_tiles_offer_pages_links_notes_and_apps()
    {
        Write("one", "notes/Routes.md", "x");
        main.Reload(selectFolder: "one", launchAutostart: false);
        Lists.SetHave(Lists.Track.Needs().Single(n => n.Name == "Ore"), 6);
        Lists.SetHave(Lists.Track.Needs().Single(n => n.Name == "North key"), 1);
        Assert.Equal(["Last area", "Armor", "Read up"], Home.Goals.Select(g => g.Title));
        Assert.Equal(["1 of 2 · Needs South key", "0 of 2 · Needs 2 Ore and Plans", "Something to do"], Home.Goals.Select(g => g.Detail));
        Assert.Equal(["Wiki", "B", "Guide", "South map", "Routes", "Start my apps"], Home.Tiles.Select(t => t.Title));
        Home.Goals[0].OpenCommand.Execute(null);
        Assert.True(Lists.OpenList!.Entries.Single(e => e.Title == "Last area").IsOpen);
        Assert.False(main.ShowsHome);
    }

    [Fact]
    public void Reading_again_keeps_the_rows_so_a_click_is_not_lost()
    {
        SaveBox(Home.NowBox, "One with @Mira");
        SaveBox(Home.NowBox, "Two");
        Home.People[0].ToggleCommand.Execute(null);
        object[] Rows() => [Home.Latest!, .. Home.Goals, .. Home.Tiles, .. Home.Earlier, .. Home.People, .. Home.PersonLines];
        var before = Rows();
        Lists.Reload();
        Assert.True(before.SequenceEqual(Rows(), ReferenceEqualityComparer.Instance));
        Lists.SetHave(Lists.Track.Needs().Single(n => n.Name == "Ore"), 1);
        Assert.Contains("7 Ore", Home.Goals.Single(g => g.Title == "Armor").Detail);
    }

    [Fact]
    public async Task Start_my_apps_skips_what_is_running()
    {
        await main.LaunchAllAsync();
        Assert.Equal(1, host.Starts);
        Assert.Null(main.StatusMessage);
    }

    [Fact]
    public void A_long_time_away_shows_more_of_the_story_and_people_show_their_lines()
    {
        Write("one", "playthroughs/main/journal.yaml", "entries:\n" + string.Concat(Enumerable.Range(1, 12).Select(i => $"  - date: 2026-11-{i:00}\n    happened: 'Day {i}{(i % 5 == 0 ? " with @Mira" : "")}'\n")));
        Lists.Reload();
        Assert.Equal("Last played November 12, 4 weeks ago", Home.Played);   // no record, so the files say
        Assert.Equal("The story so far", Home.EarlierHeading);
        Assert.Equal(8, Home.Earlier.Count);
        Home.ShowAllEarlierCommand.Execute(null);
        Assert.Equal(11, Home.Earlier.Count);
        Assert.False(Home.HasMoreEarlier);
        Home.People.Single().ToggleCommand.Execute(null);
        Assert.Equal(["Day 10 with @Mira", "Day 5 with @Mira"], Home.PersonLines.Select(l => l.Happened));
        Home.People.Single().ToggleCommand.Execute(null);
        Assert.Empty(Home.PersonLines);
    }

    [Fact]
    public void An_unreadable_journal_is_reported_and_cannot_be_written_to()
    {
        Write("one", "playthroughs/main/journal.yaml", "entries: [oops");
        Lists.Reload();
        Assert.Contains("journal.yaml", Home.Problems);
        Assert.False(Home.ShowsNowBox || Home.ShowsLastBox);
    }

    [Fact]
    public void Sessions_follow_a_renamed_game()
    {
        main.SelectedPage = main.Pages[0];
        main.Plays.Renamed(f => f == "one" ? "uno" : f);
        Assert.Equal("uno/main", Assert.Single(main.Plays.Records).Key);
    }
}
