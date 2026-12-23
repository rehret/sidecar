using System.ComponentModel;
using System.Diagnostics;
using Sidecar.App.ViewModels;
using Sidecar.Core.Apps;
using Sidecar.Core.Config;

namespace Sidecar.App.Tests;

public sealed class MainViewModelTests : IDisposable
{
    private sealed class FakeHost : IProcessHost
    {
        public bool Fails { get; set; }
        public IEnumerable<RunningProcess> Running() => [];
        public void Start(ProcessStartInfo info) { if (Fails) throw new Win32Exception("no such file"); }
    }

    private readonly string folder = Directory.CreateTempSubdirectory("sidecar-main").FullName;

    [Fact]
    public void The_window_comes_back_as_it_was_left()
    {
        var store = new SettingsStore(Path.Combine(folder, "settings.yaml"));
        store.SaveConfigFolder(folder);
        var layout = new WindowLayout
        {
            Playthroughs = new Dictionary<string, string> { ["one"] = "hard" },
            Sections = new Dictionary<string, string> { ["one"] = "Kind" },
            NoLookup = ["one"],
            Sessions = new Dictionary<string, PlayRecord> { ["one/hard"] = new PlayRecord() },
        };
        var main = TestWindow.Build(store, new AppLauncher(new FakeHost()), layout: layout);
        Assert.Equal("hard", main.Lists.Chosen["one"]);
        Assert.Equal("Kind", main.Reference.SectionsOf["one"]);
        Assert.Contains("one", main.Lists.NoLookup);
        Assert.Equal("one/hard", Assert.Single(main.Plays.Records).Key);
    }

    [Fact]
    public void Starting_an_app_takes_down_its_earlier_error_but_no_other_message()
    {
        var game = Directory.CreateDirectory(Path.Combine(folder, "games", "g")).FullName;
        File.WriteAllText(Path.Combine(game, "game.yaml"), "name: G\napps:\n  - name: Map\n    path: C:\\map.exe\n");
        var store = new SettingsStore(Path.Combine(folder, "settings.yaml"));
        store.SaveConfigFolder(folder);
        var host = new FakeHost { Fails = true };
        var main = TestWindow.Build(store, new AppLauncher(host));
        main.Reload(selectFolder: "g");
        var app = Assert.Single(main.Apps);

        app.LaunchCommand.Execute(null);
        Assert.Contains("Couldn't start Map", main.StatusMessage);
        host.Fails = false;
        app.LaunchCommand.Execute(null);
        Assert.Null(main.StatusMessage);
        Assert.True(app.JustStarted);

        main.StatusMessage = "Couldn't save the note";
        app.LaunchCommand.Execute(null);
        Assert.Equal("Couldn't save the note", main.StatusMessage);
        main.Notes.Dispose();
    }

    [Fact]
    public void What_a_part_of_the_window_says_reaches_the_status_line()
    {
        var game = Directory.CreateDirectory(Path.Combine(folder, "games", "g")).FullName;
        File.WriteAllText(Path.Combine(game, "game.yaml"), "name: G\napps:\n  - name: Map\n    path: C:\\map.exe\n");
        var store = new SettingsStore(Path.Combine(folder, "settings.yaml"));
        store.SaveConfigFolder(folder);
        var main = TestWindow.Build(store, new AppLauncher(new FakeHost { Fails = true }));
        main.Reload(selectFolder: "g");
        var told = new List<string?>();
        main.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MainViewModel.StatusMessage)) told.Add(main.StatusMessage); };

        Assert.Single(main.Apps).LaunchCommand.Execute(null);
        Assert.Contains("Couldn't start Map", Assert.Single(told));
        main.Notes.Dispose();
    }

    [Fact]
    public void The_first_game_is_added_where_there_are_none_yet()
    {
        var store = new SettingsStore(Path.Combine(folder, "settings.yaml"));
        store.SaveConfigFolder(folder);
        var main = TestWindow.Build(store, new AppLauncher(new FakeHost()));
        main.Reload();
        Assert.True(main.HasNoGames);
        Assert.False(main.AddFirstGameCommand.CanExecute(null));

        main.NewGameName = " My game ";
        Assert.True(main.AddFirstGameCommand.CanExecute(null));
        main.AddFirstGameCommand.Execute(null);
        Assert.False(main.HasNoGames);
        Assert.Equal("My game", main.SelectedGame?.DisplayName);
        Assert.True(main.ShowsHome);
        Assert.Equal("", main.NewGameName);
        main.Notes.Dispose();
    }

    private (MainViewModel Main, FakeDialogs Dialogs) OpenTwoGames()
    {
        foreach (var (name, pages) in new[] { ("one", "A,B"), ("two", "A") })
        {
            var game = Directory.CreateDirectory(Path.Combine(folder, "games", name)).FullName;
            File.WriteAllText(Path.Combine(game, "game.yaml"), $"name: {name}\npages:\n" + string.Concat(pages.Split(',').Select(p => $"  - title: {p}\n    url: https://x.example/{p}\n")));
            Directory.CreateDirectory(Path.Combine(game, "notes"));
            foreach (var note in new[] { "first", "second" }) File.WriteAllText(Path.Combine(game, "notes", note + ".md"), note);
        }
        var store = new SettingsStore(Path.Combine(folder, "settings.yaml"));
        store.SaveConfigFolder(folder);
        var dialogs = new FakeDialogs();
        var main = TestWindow.Build(store, new AppLauncher(new FakeHost()), dialogs: dialogs);
        main.Reload(selectFolder: "one");
        return (main, dialogs);
    }

    [Fact]
    public async Task Adding_a_page_keeps_the_others_loaded_and_the_open_note_open()
    {
        var (main, dialogs) = OpenTwoGames();
        var before = main.Pages.ToList();
        var loads = 0;
        main.Notes.SelectedNote = main.Notes.Notes[1];
        main.Notes.EditorLoadRequested += (_, _, _) => loads++;
        main.SelectedPage = before[1];
        before[1].Current = new Uri("https://x.example/B/deeper");

        dialogs.Answers.Enqueue(new PageConfig { Title = "C", Url = "https://x.example/C" });
        await main.AddPageCommand.ExecuteAsync(null);

        Assert.Equal("https://x.example/B/deeper", dialogs.Offered!.Url);
        Assert.Equal(["A", "B", "C"], main.Pages.Select(p => p.Title));
        Assert.Same(before[0], main.Pages[0]);
        Assert.Same(before[1], main.Pages[1]);
        Assert.Equal("C", main.SelectedPage!.Title);
        Assert.Equal("second", main.Notes.SelectedNote!.Title);
        Assert.Equal(0, loads);
        main.Notes.Dispose();
    }

    [Fact]
    public async Task Editing_and_removing_a_page_change_only_that_one()
    {
        var (main, dialogs) = OpenTwoGames();
        var b = main.Pages[1];
        dialogs.Answers.Enqueue(new PageConfig { Title = "A2", Url = "https://x.example/A2" });
        await main.EditPage(main.Pages[0]);
        Assert.Equal(["A2", "B"], main.Pages.Select(p => p.Title));
        Assert.Same(b, main.Pages[1]);
        dialogs.Answers.Enqueue(true);
        await main.RemovePage(main.Pages[0]);
        Assert.Same(b, Assert.Single(main.Pages));
        main.Notes.Dispose();
    }

    [Fact]
    public async Task The_page_being_viewed_stays_when_only_its_title_changes()
    {
        var (main, dialogs) = OpenTwoGames();
        var b = main.SelectedPage = main.Pages[1];
        dialogs.Answers.Enqueue(new PageConfig { Title = "New title", Url = "https://x.example/B" });
        await main.EditPage(b);
        Assert.Same(b, main.SelectedPage);
        Assert.Equal("New title", b.Title);
        dialogs.Answers.Enqueue(new PageConfig { Title = "New title", Url = "https://x.example/other" });
        await main.EditPage(b);
        Assert.Equal("https://x.example/other", main.SelectedPage!.Url.ToString());
        main.Notes.Dispose();
    }

    [Fact]
    public async Task Of_two_equal_pages_the_one_picked_is_removed()
    {
        var (main, dialogs) = OpenTwoGames();
        dialogs.Answers.Enqueue(new PageConfig { Title = "A", Url = "https://x.example/A" });
        await main.AddPageCommand.ExecuteAsync(null);
        dialogs.Answers.Enqueue(true);
        await main.RemovePage(main.Pages[2]);
        Assert.Equal(["A", "B"], main.Pages.Select(p => p.Title));
        main.Notes.Dispose();
    }

    [Fact]
    public async Task Fixing_an_app_takes_down_its_start_error()
    {
        var (main, dialogs) = OpenTwoGames();
        dialogs.Answers.Enqueue(new AppConfig { Name = "Map", Path = @"C:\bad.exe" });
        await main.AddAppCommand.ExecuteAsync(null);
        main.StatusMessage = main.Apps[0].StartError = "Couldn't start Map";
        main.Reload(launchAutostart: false);
        Assert.Equal("Couldn't start Map", main.StatusMessage);
        dialogs.Answers.Enqueue(new AppConfig { Name = "Map", Path = @"C:\good.exe" });
        await main.EditApp(main.Apps[0]);
        Assert.Null(main.StatusMessage);
        main.Notes.Dispose();
    }

    [Fact]
    public void Switching_games_starts_pages_fresh_and_reopening_settings_keeps_the_note()
    {
        var (main, _) = OpenTwoGames();
        var a = main.Pages[0];
        main.SelectedGame = main.Games[1];
        Assert.NotSame(a, Assert.Single(main.Pages));

        main.Notes.SelectedNote = main.Notes.Notes[1];
        main.Notes.Detach();   // what opening the settings window does
        main.Reload(launchAutostart: false);
        Assert.Equal("second", main.Notes.SelectedNote!.Title);
        main.Notes.Dispose();
    }

    public void Dispose() => Directory.Delete(folder, recursive: true);
}
