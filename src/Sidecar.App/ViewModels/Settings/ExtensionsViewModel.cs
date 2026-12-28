using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.App.Services;
using Sidecar.App.Services.Dialogs;
using Sidecar.Core.Config;
using Sidecar.Core.Extensions;

namespace Sidecar.App.ViewModels.Settings;

/// <summary>The Extensions section on General: the list, and adding from the store or a folder.</summary>
public sealed partial class ExtensionsViewModel : ObservableObject
{
    private readonly BrowserExtensions extensions;
    private readonly IQuestions questions;
    private readonly IFilePickers filePickers;
    private readonly ISettingsDialogs settingsDialogs;
    private readonly IReadOnlyList<GameEntry> games;
    private readonly string? openGame;
    private readonly Func<string?, string?> finalFolder;

    /// <param name="games">The games there are, for naming them.</param>
    /// <param name="openGame">The folder of the game open in the main window, which a new extension can be kept to.</param>
    /// <param name="finalFolder">Where a game's folder is now, after renames in the settings window that the list follows only once it closes.</param>
    public ExtensionsViewModel(BrowserExtensions extensions, IQuestions questions, IFilePickers filePickers, ISettingsDialogs settingsDialogs, IReadOnlyList<GameEntry> games, string? openGame,
        Func<string?, string?>? finalFolder = null)
    {
        (this.extensions, this.questions, this.filePickers, this.settingsDialogs, this.games, this.openGame) = (extensions, questions, filePickers, settingsDialogs, games, openGame);
        this.finalFolder = finalFolder ?? (f => f);
        // Started, updated or changed elsewhere: the rows, the Add buttons and the problem follow.
        extensions.Changed += Refresh;
        Refresh();
    }

    /// <summary>Stops following the extensions, when the settings window closes.</summary>
    public void Close() => extensions.Changed -= Refresh;

    public ObservableCollection<ExtensionRowViewModel> Rows { get; } = [];

    public bool HasNone => Rows.Count == 0;

    /// <summary>Why extensions can't run, or which couldn't start; else what was last done.</summary>
    [ObservableProperty] private string? status;

    public bool CanAdd => extensions.IsRunning;

    [RelayCommand]
    private async Task AddFromStore()
    {
        var link = await questions.AskText("Add from Chrome Web Store", "Paste the address of the extension's page in the Chrome Web Store, such as https://chromewebstore.google.com/detail/ublock-origin-lite/ddkjiahejlhfcafbddmgiahcphecmpfh.");
        if (link is null) return;
        if (StoreLink.ReadId(link) is not { } id)
        {
            Status = "That isn't the address of an extension's page in the Chrome Web Store.";
            return;
        }
        if (await AskGames() is not { } chosen) return;
        await AddAsync(() => extensions.AddFromStoreAsync(id, chosen.Games), "Downloading the extension...");
    }

    [RelayCommand]
    private async Task AddFromFolder()
    {
        if (await filePickers.PickFolder("Choose an unpacked extension's folder") is not { } folder) return;
        if (await AskGames() is not { } chosen) return;
        await AddAsync(() => extensions.AddFromFolderAsync(folder, chosen.Games), "Adding the extension...");
    }

    private async Task AddAsync(Func<Task<ExtensionConfig>> add, string busy)
    {
        Status = busy;
        try { Status = $"{(await add()).Name} is added. Pages opened from now on use it."; }
        catch (Exception e) { Status = $"Couldn't add the extension: {e.Message}"; }
        Refresh();
    }

    /// <summary>Every game, or only the one open, when there's one open. Null when the question was closed.</summary>
    private async Task<ChosenGames?> AskGames()
    {
        if (NameOf(openGame) is not { } name) return new ChosenGames(null);
        var choice = await questions.Choose("Add extension", $"Use it in every game, or only in {name}?", "Every game", $"Only in {name}");
        return choice switch { 0 => new ChosenGames(null), 1 => new ChosenGames([openGame!]), _ => null };
    }

    internal async Task SetOnAsync(ExtensionRowViewModel row, bool on)
    {
        await Try(() => extensions.SetOffAsync(row.FolderName, !on));
        Refresh();
    }

    internal async Task ChooseGamesAsync(ExtensionRowViewModel row)
    {
        var current = row.Games?.Select(g => finalFolder(g) ?? g).ToList();
        if (await settingsDialogs.ChooseGames(row.Name, games.Select(g => (g.FolderName, g.DisplayName)).ToList(), current) is not { } chosen) return;
        await Try(() => extensions.SetGamesAsync(row.FolderName, chosen.Games));
        Refresh();
    }

    internal async Task RemoveAsync(ExtensionRowViewModel row)
    {
        if (!await questions.Confirm("Remove extension", $"Remove {row.Name}? The settings it kept go too.", "Remove")) return;
        await Try(() => extensions.RemoveAsync(row.FolderName));
        Refresh();
    }

    private async Task Try(Func<Task> change)
    {
        try { await change(); }
        catch (Exception e) { Status = $"Couldn't change the extension: {e.Message}"; }
    }

    private void Refresh()
    {
        Rows.Clear();
        foreach (var extension in extensions.List) Rows.Add(new ExtensionRowViewModel(extension, DescribeGames(extension.Games), this));
        Status ??= extensions.Problem;
        OnPropertyChanged(nameof(HasNone));
        OnPropertyChanged(nameof(CanAdd));
    }

    private string DescribeGames(List<string>? folders) => folders switch
    {
        null => "every game",
        [] => "no game",
        _ => string.Join(", ", folders.Select(f => NameOf(finalFolder(f)) ?? f)),
    };

    private string? NameOf(string? folder) =>
        folder is null ? null : games.FirstOrDefault(g => string.Equals(g.FolderName, folder, StringComparison.OrdinalIgnoreCase))?.DisplayName;
}
