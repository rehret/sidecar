using Sidecar.App.Services;
using Sidecar.App.ViewModels.Settings;
using Sidecar.Core.Config;

namespace Sidecar.App.Tests;

public class SettingsViewModelTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "sidecar-app-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(root, true); } catch (IOException) { } }

    private (SettingsViewModel Vm, FakeDialogs Dialogs) Create()
    {
        var store = new SettingsStore(Path.Combine(root, "settings.yaml"));
        store.SaveConfigFolder(Path.Combine(root, "config"));
        var dialogs = new FakeDialogs();
        return (new SettingsViewModel(store, null, dialogs, dialogs, dialogs), dialogs);
    }

    [Fact]
    public async Task Adding_a_game_and_a_page_selects_them_and_writes_the_file()
    {
        var (vm, dialogs) = Create();
        dialogs.Answers.Enqueue("Elden Ring");
        await vm.AddGameCommand.ExecuteAsync(null);
        Assert.Equal("elden-ring", vm.SelectedGame!.FolderName);

        dialogs.Answers.Enqueue(new PageConfig { Title = "Wiki", Url = "https://a" });
        await vm.AddPageCommand.ExecuteAsync(null);
        Assert.Equal("Wiki", vm.SelectedPage!.Title);
        Assert.Null(vm.Error);
        Assert.Contains("url: https://a", File.ReadAllText(Path.Combine(root, "config", "games", "elden-ring", "game.yaml")));
    }

    [Fact]
    public async Task Renames_are_followed_so_the_main_window_can_reselect_the_game()
    {
        var (vm, dialogs) = Create();
        dialogs.Answers.Enqueue("Elden Ring");
        await vm.AddGameCommand.ExecuteAsync(null);

        vm.GameName = "Nightreign";
        vm.SaveNameCommand.Execute(null);
        vm.GameName = "Nightreign 2";
        vm.SaveNameCommand.Execute(null);

        Assert.Equal("nightreign-2", vm.FinalFolder("elden-ring"));
        Assert.Equal("nightreign-2", vm.SelectedGame!.FolderName);
    }

    [Fact]
    public async Task Bad_input_shows_an_error_instead_of_throwing()
    {
        var (vm, dialogs) = Create();
        dialogs.Answers.Enqueue("G");
        await vm.AddGameCommand.ExecuteAsync(null);
        dialogs.Answers.Enqueue(new PageConfig { Title = "x", Url = "not a url" });
        await vm.AddPageCommand.ExecuteAsync(null);
        Assert.Contains("http", vm.Error);
        Assert.Empty(vm.Pages);
    }

    [Fact]
    public async Task Editing_an_item_changed_outside_shows_an_error_and_reloads()
    {
        var (vm, dialogs) = Create();
        dialogs.Answers.Enqueue("G");
        await vm.AddGameCommand.ExecuteAsync(null);
        dialogs.Answers.Enqueue(new PageConfig { Title = "A", Url = "https://a" });
        await vm.AddPageCommand.ExecuteAsync(null);

        File.WriteAllText(Path.Combine(root, "config", "games", "g", "game.yaml"), "name: G\npages:\n  - title: B\n    url: https://b\n");
        dialogs.Answers.Enqueue(true);
        await vm.RemovePageCommand.ExecuteAsync(null);

        Assert.Contains("changed outside Sidecar", vm.Error);
        Assert.Equal("B", Assert.Single(vm.Pages).Title);
    }
}

public class SettingsNavigationTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "sidecar-app-tests", Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(root, true); } catch (IOException) { } }

    private SettingsViewModel Open(params string[] games)
    {
        var store = new SettingsStore(Path.Combine(root, "settings.yaml"));
        store.SaveConfigFolder(root);
        foreach (var game in games) new GameEditor(root).CreateGame(game);
        openedDialogs = new FakeDialogs();
        return new SettingsViewModel(store, null, openedDialogs, openedDialogs, openedDialogs);
    }

    /// <summary>What answers the dialogs of the settings <see cref="Open"/> opened last.</summary>
    private FakeDialogs openedDialogs = new();

    [Fact]
    public void A_game_whose_settings_cannot_be_read_can_be_picked_but_not_edited()
    {
        Directory.CreateDirectory(Path.Combine(root, "games", "broken"));
        File.WriteAllText(Path.Combine(root, "games", "broken", "game.yaml"), "name: [unclosed\n");
        var vm = Open();
        vm.SelectedGame = Assert.Single(vm.Games);
        Assert.False(vm.HasSelection);
        Assert.Equal("broken", vm.Heading);
        Assert.False(vm.NameChanged);
    }

    [Fact]
    public void General_opens_when_there_are_no_games() => Assert.True(Open().GeneralOpen);

    [Fact]
    public void General_stays_open_through_a_change_made_there_and_closes_for_a_game()
    {
        var vm = Open("A", "B");
        Assert.False(vm.GeneralOpen);
        vm.ShowGeneralCommand.Execute(null);
        Assert.Equal("General", vm.Heading);
        new SettingsStore(Path.Combine(root, "settings.yaml")).SaveConfigFolder(root);
        vm.DeleteGameCommand.Execute(null);   // nothing selected: does nothing
        Assert.True(vm.GeneralOpen);
        vm.SelectedGame = vm.Games[1];
        Assert.False(vm.GeneralOpen);
        Assert.Equal("B", vm.Heading);
    }

    [Fact]
    public void Save_is_offered_only_while_something_changed()
    {
        var vm = Open("A");
        Assert.False(vm.NameChanged || vm.ProcessChanged);
        vm.GameName = "A2";
        vm.GameProcess = "a.exe";
        Assert.True(vm.NameChanged && vm.ProcessChanged);
        vm.SaveProcessCommand.Execute(null);
        Assert.False(vm.ProcessChanged);
    }

    [Fact]
    public void What_is_typed_survives_other_actions()
    {
        var vm = Open("A");
        vm.GameName = "Typed";
        vm.GameProcess = "typed.exe";
        vm.SaveNameCommand.Execute(null);
        Assert.Equal("typed", vm.SelectedGame!.FolderName);
        Assert.Equal("typed.exe", vm.GameProcess);
        vm.GameName = "Again";
        vm.SaveProcessCommand.Execute(null);
        Assert.Equal("Again", vm.GameName);
        Assert.Equal("typed.exe", Assert.IsType<ReadableGame>(vm.SelectedGame).Config.Process);
    }

    [Fact]
    public async Task A_broken_file_is_reported_and_left_alone()
    {
        var vm = Open("A");
        var file = Path.Combine(root, "games", "a", "game.yaml");
        File.WriteAllText(file, "name: [A\npages: }");
        openedDialogs.Answers.Enqueue(new PageConfig { Title = "P", Url = "https://p" });
        await vm.AddPageCommand.ExecuteAsync(null);
        Assert.Contains("game.yaml has a mistake", vm.Error);
        Assert.Equal("name: [A\npages: }", File.ReadAllText(file));
    }

    [Fact]
    public async Task A_game_folder_that_went_away_is_not_brought_back()
    {
        var vm = Open("A");
        Directory.Delete(Path.Combine(root, "games", "a"), true);
        openedDialogs.Answers.Enqueue(new PageConfig { Title = "P", Url = "https://p" });
        await vm.AddPageCommand.ExecuteAsync(null);
        Assert.Contains("no longer exists", vm.Error);
        Assert.False(Directory.Exists(Path.Combine(root, "games", "a")));
    }

    [Fact]
    public void Row_actions_act_on_their_own_row_whatever_is_selected()
    {
        var vm = Open("A");
        foreach (var t in new[] { "1", "2", "3" }) new GameEditor(root).AddPage("a", new PageConfig { Title = t, Url = "https://x/" + t });
        var dialogs = new FakeDialogs();
        vm = new SettingsViewModel(new SettingsStore(Path.Combine(root, "settings.yaml")), "a", dialogs, dialogs, dialogs);
        dialogs.Answers.Enqueue(true);
        vm.SelectedPage = vm.Pages[0];
        vm.MovePageUpCommand.Execute(vm.Pages[2]);
        vm.RemovePageCommand.Execute(vm.Pages[0]);
        Assert.Equal(["3", "2"], vm.Pages.Select(p => p.Title));
    }
}

public class SettingsRenameCycleTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "sidecar-app-tests", Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(root, true); } catch (IOException) { } }

    [Fact]
    public async Task Renaming_back_to_an_earlier_name_returns_the_folder()
    {
        var store = new SettingsStore(Path.Combine(root, "settings.yaml"));
        store.SaveConfigFolder(Path.Combine(root, "config"));
        var editor = new GameEditor(Path.Combine(root, "config"));
        editor.CreateGame("Elden Ring");
        var none = new FakeDialogs();
        var vm = new SettingsViewModel(store, "elden-ring", none, none, none);

        vm.GameName = "Nightreign";
        vm.SaveNameCommand.Execute(null);
        vm.GameName = "Elden Ring";
        vm.SaveNameCommand.Execute(null);

        var result = await Task.Run(() => vm.FinalFolder("elden-ring")).WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal("elden-ring", result);
    }

    [Fact]
    public void A_name_another_game_took_over_still_leads_to_the_first_game()
    {
        var store = new SettingsStore(Path.Combine(root, "settings.yaml"));
        store.SaveConfigFolder(root);
        foreach (var game in new[] { "one", "two" }) new GameEditor(root).CreateGame(game);
        var none = new FakeDialogs();
        var vm = new SettingsViewModel(store, "one", none, none, none);
        void Rename(string folder, string name)
        {
            vm.SelectedGame = vm.Games.Single(g => g.FolderName == folder);
            vm.GameName = name;
            vm.SaveNameCommand.Execute(null);
        }
        Rename("one", "x");
        Rename("two", "one");
        Rename("one", "y");
        Assert.Equal("x", vm.FinalFolder("one"));
        Assert.Equal("y", vm.FinalFolder("two"));
    }
}
