using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.App.Controls;
using Sidecar.App.Services;
using Sidecar.App.Services.Dialogs;
using Sidecar.App.ViewModels.Lists;
using Sidecar.Core.Config;
using Sidecar.Core.Lists;
using Sidecar.Core.Lists.Lookups;
using Sidecar.Core.Notes;
using Sidecar.Core.Yaml;

namespace Sidecar.App.ViewModels.Settings;

/// <summary>
/// The settings window: every setting in settings.yaml and game.yaml has an action here.
/// Each change is written immediately; the list re-reads the files after every change.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly SettingsStore store;
    private readonly Dictionary<string, string> renames = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="selectFolder">The game to open on, by its folder; none opens the first.</param>
    /// <param name="recycleBin">Where deleted games and pictures go; none is the Windows Recycle Bin.</param>
    public SettingsViewModel(SettingsStore store, string? selectFolder, IQuestions questions, IFilePickers filePickers, ISettingsDialogs settingsDialogs, IRecycleBin? recycleBin = null, Updates? updates = null, BrowserExtensions? extensions = null)
    {
        (this.store, this.questions, this.filePickers, this.settingsDialogs, this.recycleBin, Updates) = (store, questions, filePickers, settingsDialogs, recycleBin, updates);
        sharing = new GameSharing(questions, filePickers, settingsDialogs, extensions, () => DateOnly.FromDateTime(DateTime.Now));
        Reload(selectFolder);
        if (extensions is not null) Extensions = new ExtensionsViewModel(extensions, questions, filePickers, settingsDialogs, Games, selectFolder, FinalFolder);
    }

    private readonly IQuestions questions;
    private readonly IFilePickers filePickers;
    private readonly ISettingsDialogs settingsDialogs;
    private readonly IRecycleBin? recycleBin;
    private readonly GameSharing sharing;

    public ObservableCollection<GameEntry> Games { get; } = [];
    public ObservableCollection<PageConfig> Pages { get; } = [];
    public ObservableCollection<AppConfig> Apps { get; } = [];
    public ObservableCollection<PlaythroughFolder> Playthroughs { get; } = [];

    [ObservableProperty] private string configFolder = "";
    [ObservableProperty] private GameEntry? selectedGame;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NameChanged))] private string gameName = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ProcessChanged))] private string gameProcess = "";
    [ObservableProperty] private PageConfig? selectedPage;
    [ObservableProperty] private AppConfig? selectedApp;
    [ObservableProperty] private string? error;

    /// <summary>The General page is open instead of a game. It's also what's left when there are no games.</summary>
    [ObservableProperty] private bool generalOpen;

    public bool HasSelection => SelectedGame is ReadableGame;
    public string Version => $"Sidecar {AppVersion.Text}";

    /// <summary>Sidecar's updates, checked from General; none in tests.</summary>
    public Updates? Updates { get; }

    /// <summary>The browser extensions, on General; none in tests.</summary>
    public ExtensionsViewModel? Extensions { get; }
    public string Heading => SelectedGame?.DisplayName ?? "General";
    public bool NoPages => Pages.Count == 0;
    public bool NoApps => Apps.Count == 0;
    public bool CanRemovePlaythrough => Playthroughs.Count > 1;

    // A Save button shows only while there's something to save.
    public bool NameChanged => SelectedGame is ReadableGame { Config: var config } && GameName.Trim() != config.Name;
    public bool ProcessChanged => SelectedGame is ReadableGame { Config: var config } && GameProcess.Trim() != (config.Process ?? "");

    /// <summary>The game added last, so the main window can open it.</summary>
    public string? AddedFolder { get; private set; }
    public string? SelectedProblems => SelectedGame is { Problems.Count: > 0 } g ? string.Join("\n", g.Problems) : null;

    /// <summary>Where a game's folder went, following renames made in this window.</summary>
    public string? FinalFolder(string? folder) =>
        folder is not null && renames.TryGetValue(folder, out var current) ? current : folder;

    /// <summary>
    /// Records where the folder a game had when this window opened is now. Only that first name
    /// counts: a name the game left can belong to another game since.
    /// </summary>
    private void RecordRename(string from, string to)
    {
        var first = renames.FirstOrDefault(r => string.Equals(r.Value, from, StringComparison.OrdinalIgnoreCase)).Key;
        if (first is not null) renames[first] = to;
        else renames.TryAdd(from, to);
    }

    private GameEditor Editor => new(ConfigFolder, recycleBin);

    /// <param name="sameGame">The folder to select is the current game's new name.</param>
    private void Reload(string? selectFolder, bool sameGame = false)
    {
        // A name or program still being typed survives the re-read, whatever caused it.
        var (typedIn, name, process) = (SelectedGame?.FolderName, NameChanged ? GameName : null, ProcessChanged ? GameProcess : null);
        var (settings, loadError) = store.Load();
        if (loadError is not null) Error = loadError;
        ConfigFolder = settings.EffectiveConfigFolder;
        var keep = selectFolder ?? SelectedGame?.FolderName;
        var general = GeneralOpen && selectFolder is null;
        Games.Clear();
        foreach (var game in GameLibrary.Load(ConfigFolder)) Games.Add(game);
        SelectedGame = general ? null
            : Games.FirstOrDefault(g => string.Equals(g.FolderName, keep, StringComparison.OrdinalIgnoreCase)) ?? Games.FirstOrDefault();
        GeneralOpen = SelectedGame is null;
        if (SelectedGame is null || !(sameGame || string.Equals(SelectedGame.FolderName, typedIn, StringComparison.OrdinalIgnoreCase))) return;
        GameName = name ?? GameName;
        GameProcess = process ?? GameProcess;
    }

    partial void OnSelectedGameChanged(GameEntry? value)
    {
        Pages.Clear();
        Apps.Clear();
        Playthroughs.Clear();
        var config = (value as ReadableGame)?.Config;
        GameName = config?.Name ?? "";
        GameProcess = config?.Process ?? "";
        foreach (var page in config?.Pages ?? []) Pages.Add(page);
        foreach (var app in config?.Apps ?? []) Apps.Add(app);
        if (value is ReadableGame) foreach (var p in ListFiles.Playthroughs(value.FolderPath)) Playthroughs.Add(p);
        if (value is not null) GeneralOpen = false;
        Sites.Refresh();
        foreach (var name in new[] { nameof(HasSelection), nameof(SelectedProblems), nameof(Heading), nameof(NoPages), nameof(NoApps), nameof(CanRemovePlaythrough), nameof(NameChanged), nameof(ProcessChanged) })
            OnPropertyChanged(name);
    }

    [RelayCommand]
    private void ShowGeneral()
    {
        SelectedGame = null;
        GeneralOpen = true;
    }

    /// <summary>Runs a change, shows any error, and re-reads the files.</summary>
    private void Apply(Action change, string? selectFolder = null, Func<string>? renamedTo = null, int? selectPage = null, int? selectApp = null)
    {
        Error = null;
        try { change(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or YamlPatchException or GameChangedException or OperationCanceledException)
        {
            Error = e.Message;
        }
        Reload(renamedTo?.Invoke() ?? selectFolder, sameGame: renamedTo is not null);
        if (selectPage is { } p && p >= 0 && p < Pages.Count) SelectedPage = Pages[p];
        if (selectApp is { } a && a >= 0 && a < Apps.Count) SelectedApp = Apps[a];
    }

    // ---- look-up sites ----

    private SitesViewModel? sites;
    /// <summary>Where goals and needs get their links by name.</summary>
    public SitesViewModel Sites => sites ??= new SitesViewModel(() => (SelectedGame as ReadableGame)?.Config.Lookup ?? [], SetSites, () => ListsViewModel.SampleName(ListsOfGame()), () => LookUps.Detect(ListsOfGame()), () => questions, () => settingsDialogs);

    private IReadOnlyList<GoalListDefinition> ListsOfGame()
    {
        try { return SelectedGame is { } game ? ListFiles.AllLists(game.FolderPath) : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }   // only for a suggestion
    }

    private bool SetSites(IReadOnlyList<LookupConfig> now, IReadOnlyList<LookupConfig> wanted, IReadOnlyList<int?> was)
    {
        if (SelectedGame is not ReadableGame game) return false;
        Apply(() => LookupSites.Change(Editor, game, now, wanted, was));
        return Error is null;
    }

    // ---- config folder ----

    [RelayCommand]
    private async Task ChangeConfigFolder()
    {
        var folder = await filePickers.PickFolder("Pick the folder that holds (or will hold) Sidecar's games");
        if (folder is null) return;
        Apply(() => store.SaveConfigFolder(folder));
    }

    [RelayCommand]
    private void UseDefaultConfigFolder() => Apply(() => store.SaveConfigFolder(AppSettings.DefaultConfigFolder));

    [RelayCommand]
    private void OpenConfigFolder()
    {
        Directory.CreateDirectory(ConfigFolder);
        Process.Start(new ProcessStartInfo(ConfigFolder) { UseShellExecute = true })?.Dispose();
    }

    [RelayCommand]
    private void OpenGameFolder()
    {
        if (SelectedGame is { } game && Directory.Exists(game.FolderPath)) Process.Start(new ProcessStartInfo(game.FolderPath) { UseShellExecute = true })?.Dispose();
    }

    // ---- games ----

    [RelayCommand]
    private async Task AddGame()
    {
        var name = await questions.AskText("Add game", "Game name:");
        if (name is null) return;
        string? folder = null;
        Apply(() => folder = Editor.CreateGame(name));
        if (folder is null) return;
        AddedFolder = folder;
        Reload(folder);
    }

    /// <summary>Writes the game's setup to a .sidecar file to send someone.</summary>
    [RelayCommand]
    private async Task ShareGame()
    {
        if (SelectedGame is ReadableGame game) await sharing.ShareAsync(game);
    }

    /// <summary>Brings in a .sidecar file someone sent: as a new game, or into one of the games.</summary>
    [RelayCommand]
    private async Task AddSharedGame()
    {
        var games = Games.OfType<ReadableGame>().Select(g => (g.FolderName, g.DisplayName)).ToList();
        var folder = await sharing.AddSharedAsync(ConfigFolder, games);
        if (folder is null) return;
        if (!games.Any(g => g.FolderName == folder)) AddedFolder = folder;
        Reload(folder);
    }

    [RelayCommand]
    private async Task DeleteGame()
    {
        if (SelectedGame is not { } game) return;
        if (!await questions.Confirm("Delete game", $"Move \"{game.DisplayName}\" and its notes to the Recycle Bin?", "Delete")) return;
        Apply(() => Editor.DeleteGame(game.FolderName), selectFolder: "");
    }

    /// <summary>For the open game's notes and reference.</summary>
    [RelayCommand]
    private async Task CleanUpPictures()
    {
        if (SelectedGame is { } game) await CleanUp([game], game.DisplayName);
    }

    [RelayCommand]
    private Task CleanUpAllPictures() => CleanUp([.. Games], null);

    /// <param name="game">The one game's name, or null for every game.</param>
    private async Task CleanUp(IReadOnlyList<GameEntry> games, string? game)
    {
        Error = null;
        IReadOnlyList<UnusedPicture> unused;
        try { unused = [.. games.SelectMany(g => g.FindUnusedPictures())]; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Error = e.Message;
            return;
        }
        if (unused.Count == 0)
        {
            await questions.Inform("Clean up unused pictures", game is null ? "No game has pictures that nothing uses." : $"{game} has no pictures that nothing uses.");
            return;
        }
        if (!await settingsDialogs.ConfirmPictureCleanup(unused, game)) return;
        Apply(() => Editor.RemovePictures(unused), selectFolder: SelectedGame?.FolderName);
    }

    [RelayCommand]
    private void SaveName()
    {
        if (SelectedGame is not { } game || GameName.Trim() == (game as ReadableGame)?.Config.Name) return;
        var folder = game.FolderName;
        Apply(() =>
        {
            folder = Editor.RenameGame(game.FolderName, GameName, out var problem);
            if (folder != game.FolderName) RecordRename(game.FolderName, folder);
            if (problem is not null) throw new IOException(problem);
        }, renamedTo: () => folder);
    }

    [RelayCommand]
    private void SaveProcess()
    {
        if (SelectedGame is not { } game || GameProcess.Trim() == ((game as ReadableGame)?.Config.Process ?? "")) return;
        Apply(() => Editor.SetProcess(game.FolderName, GameProcess));
    }

    // ---- playthroughs ----

    /// <summary>Adds a playthrough. Shared lists are in it already; one's own lists come along only when asked.</summary>
    [RelayCommand]
    private async Task AddPlaythrough()
    {
        if (SelectedGame is not { } game) return;
        if (await questions.AskText("Add playthrough", "What do you call it? A character, a farm, a campaign:") is not { } name) return;
        var withOwn = Playthroughs.Where(p => ListFiles.Lists(game.FolderPath, p.Folder).Any(l => !l.Shared)).ToList();
        var from = -1;
        if (withOwn.Count > 0)
        {
            var choice = await questions.Choose("Add playthrough", "Some playthroughs have lists of their own. Which lists should the new one start with?",
                ["The shared lists", .. withOwn.Select(p => $"Also copies of {p.Name}'s")]);
            if (choice < 0) return;
            from = choice - 1;
        }
        var source = from >= 0 ? withOwn[from] : Playthroughs.FirstOrDefault();
        Apply(() => new PlaythroughEditor(game.FolderPath).Create(name, source?.Folder ?? ListFiles.MainPlaythrough, copyOwn: from >= 0));
    }

    [RelayCommand]
    private async Task RenamePlaythrough(PlaythroughFolder item)
    {
        if (SelectedGame is not { } game || await questions.AskText("Rename playthrough", "New name:", item.Name) is not { } name || name == item.Name) return;
        Apply(() => new PlaythroughEditor(game.FolderPath).Rename(item.Folder, name));
    }

    [RelayCommand]
    private async Task RemovePlaythrough(PlaythroughFolder item)
    {
        if (SelectedGame is not { } game) return;
        if (!await questions.Confirm("Delete playthrough", $"Move \"{item.Name}\", its progress, its journal and its own lists to the Recycle Bin? Shared lists stay.", "Delete")) return;
        Apply(() => new PlaythroughEditor(game.FolderPath).Delete(item.Folder));
    }

    // ---- pages ----

    [RelayCommand]
    private async Task AddPage(PageConfig? start)
    {
        if (SelectedGame is not { } game) return;
        var page = await settingsDialogs.EditPage(start, adding: true);
        if (page is null) return;
        Apply(() => Editor.AddPage(game.FolderName, page), selectPage: Pages.Count);
    }

    [RelayCommand]
    private async Task EditPage(PageConfig? item)
    {
        SelectedPage = item ?? SelectedPage;
        if (SelectedGame is not { } game || SelectedPage is not { } current) return;
        var index = Pages.IndexOf(current);
        var page = await settingsDialogs.EditPage(current);
        if (page is null) return;
        Apply(() => Editor.UpdatePage(game.FolderName, index, current, page), selectPage: index);
    }

    [RelayCommand]
    private async Task RemovePage(PageConfig? item)
    {
        SelectedPage = item ?? SelectedPage;
        if (SelectedGame is not { } game || SelectedPage is not { } current) return;
        var name = string.IsNullOrWhiteSpace(current.Title) ? current.Url : current.Title;
        if (!await questions.Confirm("Remove page", $"Remove \"{name}\" from {game.DisplayName}?", "Remove")) return;
        var index = Pages.IndexOf(current);
        Apply(() => Editor.RemovePage(game.FolderName, index, current), selectPage: Math.Min(index, Pages.Count - 2));
    }

    [RelayCommand] private void MovePageUp(PageConfig? item) => MovePage(item, -1);
    [RelayCommand] private void MovePageDown(PageConfig? item) => MovePage(item, 1);

    private void MovePage(PageConfig? item, int delta)
    {
        SelectedPage = item ?? SelectedPage;
        if (SelectedGame is not { } game || SelectedPage is not { } current) return;
        var from = Pages.IndexOf(current);
        var to = from + delta;
        if (to < 0 || to >= Pages.Count) return;
        Apply(() => Editor.MovePage(game.FolderName, from, to, current), selectPage: to);
    }

    [RelayCommand]
    private void ReorderPages(Reorder move)
    {
        if (SelectedGame is { } game) Apply(() => Editor.MovePage(game.FolderName, move.From, move.To, (PageConfig)move.Item), selectPage: move.To);
    }

    // ---- apps ----

    [RelayCommand]
    private void ReorderApps(Reorder move)
    {
        if (SelectedGame is { } game) Apply(() => Editor.MoveApp(game.FolderName, move.From, move.To, (AppConfig)move.Item), selectApp: move.To);
    }

    [RelayCommand]
    private async Task AddApp()
    {
        if (SelectedGame is not { } game) return;
        var app = await settingsDialogs.EditApp(null);
        if (app is null) return;
        Apply(() => Editor.AddApp(game.FolderName, app), selectApp: Apps.Count);
    }

    [RelayCommand]
    private async Task EditApp(AppConfig? item)
    {
        SelectedApp = item ?? SelectedApp;
        if (SelectedGame is not { } game || SelectedApp is not { } current) return;
        var index = Apps.IndexOf(current);
        var app = await settingsDialogs.EditApp(current);
        if (app is null) return;
        Apply(() => Editor.UpdateApp(game.FolderName, index, current, app), selectApp: index);
    }

    [RelayCommand]
    private async Task RemoveApp(AppConfig? item)
    {
        SelectedApp = item ?? SelectedApp;
        if (SelectedGame is not { } game || SelectedApp is not { } current) return;
        var name = string.IsNullOrWhiteSpace(current.Name) ? current.Path : current.Name;
        if (!await questions.Confirm("Remove app", $"Remove \"{name}\" from {game.DisplayName}? The program itself isn't touched.", "Remove")) return;
        var index = Apps.IndexOf(current);
        Apply(() => Editor.RemoveApp(game.FolderName, index, current), selectApp: Math.Min(index, Apps.Count - 2));
    }

    [RelayCommand] private void MoveAppUp(AppConfig? item) => MoveApp(item, -1);
    [RelayCommand] private void MoveAppDown(AppConfig? item) => MoveApp(item, 1);

    private void MoveApp(AppConfig? item, int delta)
    {
        SelectedApp = item ?? SelectedApp;
        if (SelectedGame is not { } game || SelectedApp is not { } current) return;
        var from = Apps.IndexOf(current);
        var to = from + delta;
        if (to < 0 || to >= Apps.Count) return;
        Apply(() => Editor.MoveApp(game.FolderName, from, to, current), selectApp: to);
    }
}
