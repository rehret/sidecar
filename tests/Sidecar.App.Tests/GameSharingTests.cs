using Sidecar.App.Services.Dialogs;
using Sidecar.App.ViewModels.Settings;
using Sidecar.Core.Config;
using Sidecar.Core.Lists;
using Sidecar.Core.Sharing;

namespace Sidecar.App.Tests;

/// <summary>Sharing a game from the settings window, and bringing one in there.</summary>
public sealed class GameSharingTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "sidecar-app-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(root, true); } catch (IOException) { } }

    private string File => Path.Combine(root, "Destiny 2.sidecar");

    private static void Put(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllText(path, text.ReplaceLineEndings("\n"));
    }

    /// <summary>A settings window over a config folder of its own, with Destiny 2 selected when it's there.</summary>
    private (SettingsViewModel Vm, FakeDialogs Dialogs) Open(string config)
    {
        var store = new SettingsStore(Path.Combine(root, config + ".yaml"));
        store.SaveConfigFolder(Path.Combine(root, config));
        var dialogs = new FakeDialogs();
        return (new SettingsViewModel(store, "destiny-2", dialogs, dialogs, dialogs), dialogs);
    }

    private void MakeMyGame()
    {
        Put(Path.Combine(root, "mine", "games", "destiny-2", "game.yaml"), """
            name: Destiny 2
            pages:
              - title: DIM
                url: https://app.destinyitemmanager.com
            apps:
              - name: Discord
                path: C:\Discord\Update.exe
            """);
        Put(Path.Combine(root, "mine", "games", "destiny-2", "lists", "exotics.yaml"), """
            name: Exotics
            entries:
              - title: Ascendant Punch
                links:
                  - url: https://guide.example/punch
            """);
    }

    private static readonly Func<IReadOnlyList<SharePart>, IReadOnlyList<ShareItem>> Everything = parts => parts.SelectMany(p => p.Items).Where(i => !i.IsAlreadyHere).ToList();

    private async Task Share()
    {
        MakeMyGame();
        var (mine, dialogs) = Open("mine");
        dialogs.Answers.Enqueue(Everything);
        dialogs.Answers.Enqueue(File);
        await mine.ShareGameCommand.ExecuteAsync(null);
    }

    [Fact]
    public async Task Sharing_asks_what_goes_in_and_where_then_writes_the_file()
    {
        MakeMyGame();
        var (mine, dialogs) = Open("mine");
        dialogs.Answers.Enqueue(Everything);
        dialogs.Answers.Enqueue(File);

        await mine.ShareGameCommand.ExecuteAsync(null);

        Assert.Equal([SharePartKind.Pages, SharePartKind.Lists], dialogs.ShareOffered!.Select(p => p.Kind));
        Assert.Equal("Destiny 2.sidecar", dialogs.SuggestedShareName);
        Assert.True(System.IO.File.Exists(File));
        Assert.Contains("Destiny 2.sidecar is ready to send", Assert.Single(dialogs.Informed));
    }

    [Fact]
    public async Task Closing_the_tree_writes_nothing()
    {
        MakeMyGame();
        var (mine, dialogs) = Open("mine");
        dialogs.Answers.Enqueue(null);

        await mine.ShareGameCommand.ExecuteAsync(null);

        Assert.False(System.IO.File.Exists(File));
    }

    [Fact]
    public async Task A_shared_game_comes_in_as_a_new_game_and_is_selected()
    {
        await Share();
        var (theirs, dialogs) = Open("theirs");
        dialogs.Answers.Enqueue(File);
        dialogs.Answers.Enqueue(new SharedGameTarget(null));
        dialogs.Answers.Enqueue(Everything);

        await theirs.AddSharedGameCommand.ExecuteAsync(null);

        Assert.Null(dialogs.TargetPicked);   // they have no Destiny 2 to pick
        Assert.Equal("destiny-2", theirs.AddedFolder);
        Assert.Equal("Destiny 2", theirs.SelectedGame?.DisplayName);
        var config = ((ReadableGame)theirs.SelectedGame!).Config;
        Assert.Equal(["DIM"], config.Pages.Select(p => p.Title));
        Assert.Empty(config.Apps);
    }

    [Fact]
    public async Task Into_a_game_of_the_same_name_it_merges_and_says_when_theres_nothing_new()
    {
        await Share();
        Put(Path.Combine(root, "theirs", "games", "destiny-2", "game.yaml"), "name: destiny 2\n");
        var (theirs, dialogs) = Open("theirs");
        dialogs.Answers.Enqueue(File);
        dialogs.Answers.Enqueue(new SharedGameTarget("destiny-2"));
        dialogs.Answers.Enqueue(Everything);

        await theirs.AddSharedGameCommand.ExecuteAsync(null);

        Assert.Equal("destiny-2", dialogs.TargetPicked);   // the same name, case ignored
        Assert.Null(theirs.AddedFolder);
        Assert.Single(theirs.Games);
        Assert.Equal(["Ascendant Punch"], ListFiles.LoadList(Path.Combine(root, "theirs", "games", "destiny-2", "lists", "exotics.yaml"), true).Goals.Select(g => g.Title));

        dialogs.Answers.Enqueue(File);
        dialogs.Answers.Enqueue(new SharedGameTarget("destiny-2"));
        await theirs.AddSharedGameCommand.ExecuteAsync(null);

        Assert.Equal("destiny 2 has everything in this file already.", dialogs.Informed.Last());
    }

    [Fact]
    public async Task A_game_whose_files_have_a_mistake_is_said_and_doesnt_stop_the_window()
    {
        await Share();
        Put(Path.Combine(root, "theirs", "games", "destiny-2", "game.yaml"), "name: Destiny 2\n");
        Put(Path.Combine(root, "theirs", "games", "destiny-2", "lists", "exotics.yaml"), "name: [broken\n");
        var (theirs, dialogs) = Open("theirs");
        dialogs.Answers.Enqueue(File);
        dialogs.Answers.Enqueue(new SharedGameTarget("destiny-2"));
        dialogs.Answers.Enqueue(Everything);

        await theirs.AddSharedGameCommand.ExecuteAsync(null);

        Assert.Equal("Left out Exotics: the game's own exotics.yaml has a mistake in it to fix first.", Assert.Single(dialogs.Informed));

        Put(Path.Combine(root, "theirs", "games", "destiny-2", "reference.yaml"), "items: [broken\n");
        Put(Path.Combine(root, "mine", "games", "destiny-2", "reference.yaml"), "items:\n  - title: Builds\n    url: https://builders.example\n");
        await Share();
        dialogs.Answers.Enqueue(File);
        dialogs.Answers.Enqueue(new SharedGameTarget("destiny-2"));
        dialogs.Answers.Enqueue(Everything);

        await theirs.AddSharedGameCommand.ExecuteAsync(null);

        Assert.StartsWith("Something went wrong partway", dialogs.Informed.Last());
    }

    [Fact]
    public async Task A_file_that_cant_be_opened_is_said_and_nothing_is_added()
    {
        Put(File, "not a zip");
        var (theirs, dialogs) = Open("theirs");
        dialogs.Answers.Enqueue(File);

        await theirs.AddSharedGameCommand.ExecuteAsync(null);

        Assert.Contains("isn't a zip", Assert.Single(dialogs.Informed));
        Assert.Empty(theirs.Games);
    }
}
