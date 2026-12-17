using Sidecar.App.Services;
using Sidecar.App.ViewModels;
using Sidecar.Core.Config;

namespace Sidecar.App.Tests;

public class SettingsViewModelTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "sidecar-app-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(root, true); } catch (IOException) { } }

    private sealed class FakeDialogs : IDialogs
    {
        public Queue<object?> Answers { get; } = new();
        public Task<string?> AskText(string title, string prompt, string initial = "") => Task.FromResult((string?)Answers.Dequeue());
        public Task<bool> Confirm(string title, string message, string confirmText) => Task.FromResult((bool)Answers.Dequeue()!);
        public Task<int> Choose(string title, string message, params string[] options) => Task.FromResult((int)Answers.Dequeue()!);
        public Task Inform(string title, string message) => Task.CompletedTask;
        public Task<PageConfig?> EditPage(PageConfig? page) => Task.FromResult((PageConfig?)Answers.Dequeue());
        public Task<AppConfig?> EditApp(AppConfig? app) => Task.FromResult((AppConfig?)Answers.Dequeue());
        public Task<string?> PickFolder(string title) => Task.FromResult((string?)Answers.Dequeue());
    }

    private (SettingsViewModel Vm, FakeDialogs Dialogs) Create()
    {
        var store = new SettingsStore(Path.Combine(root, "settings.yaml"));
        store.SaveConfigFolder(Path.Combine(root, "config"));
        var dialogs = new FakeDialogs();
        return (new SettingsViewModel(store, null) { Dialogs = dialogs }, dialogs);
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
        vm.RemovePageCommand.Execute(null);

        Assert.Contains("changed outside Sidecar", vm.Error);
        Assert.Equal("B", Assert.Single(vm.Pages).Title);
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
        var vm = new SettingsViewModel(store, "elden-ring");

        vm.GameName = "Nightreign";
        vm.SaveNameCommand.Execute(null);
        vm.GameName = "Elden Ring";
        vm.SaveNameCommand.Execute(null);

        var result = await Task.Run(() => vm.FinalFolder("elden-ring")).WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal("elden-ring", result);
        Assert.Equal("elden-ring", await Task.Run(() => vm.FinalFolder("nightreign")).WaitAsync(TimeSpan.FromSeconds(3)));
    }
}
