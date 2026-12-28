using CommunityToolkit.Mvvm.ComponentModel;
using Sidecar.Core.Config;
using Sidecar.Core.Extensions;

namespace Sidecar.App.Services;

/// <summary>
/// The browser extensions listed in settings: started from their folders, switched on and off as the open game
/// changes, added, changed, removed and updated from the store. settings.yaml is the list; the profile follows it.
/// </summary>
public sealed partial class BrowserExtensions(SettingsStore settings, ExtensionFolders folders, IExtensionStore store, BrowserEngine? engine = null) : ObservableObject
{
    private readonly Dictionary<string, string> ids = new(StringComparer.OrdinalIgnoreCase);   // folder name to the profile's id
    private IExtensionProfile? profile;
    private string? openGame;

    /// <summary>Why extensions can't run, or which of them couldn't start.</summary>
    [ObservableProperty] private string? problem;

    /// <summary>Extensions can be added: the profile is there.</summary>
    [ObservableProperty] private bool isRunning;

    /// <summary>The list changed.</summary>
    public event Action? Changed;

    public IReadOnlyList<ExtensionConfig> List => settings.Load().Settings.Extensions;

    /// <summary>Starts each listed extension from its folder, downloading a store one whose folder is missing, then switches them for the open game.</summary>
    public async Task StartAsync(IExtensionProfile? started, string? whyNot)
    {
        (profile, Problem, IsRunning) = (started, whyNot, started is not null);
        if (started is null) return;
        var failed = new List<string>();
        foreach (var extension in List)
        {
            try
            {
                // settings.yaml goes with a roaming account, the files don't.
                if (!folders.Has(extension.FolderName))
                {
                    if (extension.Store is not { } id) throw new InvalidDataException($"its folder {folders.PathOf(extension.FolderName)} is gone.");
                    await DownloadAsync(id, null);
                }
                ids[extension.FolderName] = await started.AddAsync(folders.PathOf(extension.FolderName));
            }
            catch (Exception e)
            {
                failed.Add($"{extension.Name}: {e.Message}");
            }
        }
        if (failed.Count > 0) Problem = "Some extensions couldn't start. " + string.Join(" ", failed);
        await SwitchAsync();
        Changed?.Invoke();
    }

    /// <summary>The popups of the extensions on in this game that have one, for their buttons.</summary>
    public IReadOnlyList<ExtensionPage> ListPopups(string? gameFolder)
    {
        var popups = new List<ExtensionPage>();
        foreach (var extension in List)
        {
            if (!extension.IsOnFor(gameFolder) || !ids.TryGetValue(extension.FolderName, out var id)) continue;
            var folder = folders.PathOf(extension.FolderName);
            ExtensionManifest manifest;
            try { manifest = ExtensionManifest.Read(folder); }
            catch (InvalidDataException) { continue; }
            if (manifest.Popup is not { } popup) continue;
            var icon = manifest.Icon is { } file ? Path.Combine(folder, file.TrimStart('/')) : null;
            popups.Add(new ExtensionPage(extension.Name, new Uri($"chrome-extension://{id}/{popup.TrimStart('/')}"), icon));
        }
        return popups;
    }

    /// <summary>The name of the extension with this id, for a page it opened; null when it isn't one of the list.</summary>
    public string? FindName(string id) =>
        List.FirstOrDefault(e => ids.TryGetValue(e.FolderName, out var known) && string.Equals(known, id, StringComparison.OrdinalIgnoreCase))?.Name;

    /// <summary>Switches on those for this game or every game and off the rest. Pages wait until it's done.</summary>
    public Task SwitchToAsync(string? gameFolder)
    {
        openGame = gameFolder;
        return engine is null ? SwitchAsync() : engine.Hold(SwitchAsync);
    }

    private async Task SwitchAsync()
    {
        if (profile is null) return;
        foreach (var extension in List)
        {
            if (!ids.TryGetValue(extension.FolderName, out var id)) continue;
            try { await profile.SetOnAsync(id, extension.IsOnFor(openGame)); }
            catch (Exception) { }   // it stays as it was; the next switch tries again
        }
    }

    /// <exception cref="InvalidDataException">The store doesn't offer it, or it's an older kind of extension.</exception>
    public async Task<ExtensionConfig> AddFromStoreAsync(string id, List<string>? games)
    {
        if (List.Any(e => e.Store == id)) throw new InvalidDataException("This extension is added already.");
        RequireProfile();
        var manifest = await DownloadAsync(id, null) ?? throw new InvalidDataException("The store has no version of it for this browser.");
        return await InstallAsync(new ExtensionConfig { Name = manifest.Name, Store = id, Version = manifest.Version, Games = games });
    }

    /// <summary>Copies an unpacked extension into a folder of Sidecar's, so it keeps its id and settings if the original moves.</summary>
    public async Task<ExtensionConfig> AddFromFolderAsync(string source, List<string>? games)
    {
        RequireProfile();
        var manifest = Usable(ExtensionManifest.Read(source));
        var name = folders.NewFolderName(manifest.Name);
        folders.Replace(name, copy => ExtensionFolders.Copy(source, copy));
        return await InstallAsync(new ExtensionConfig { Name = manifest.Name, Folder = name, Version = manifest.Version, Games = games });
    }

    private async Task<ExtensionConfig> InstallAsync(ExtensionConfig added)
    {
        try { ids[added.FolderName] = await RequireProfile().AddAsync(folders.PathOf(added.FolderName)); }
        catch
        {
            folders.Delete(added.FolderName);
            throw;
        }
        Save([.. List, added]);
        await SwitchToAsync(openGame);
        return added;
    }

    public Task SetOffAsync(int index, bool off) => ChangeAsync(index, e => e.Off = off);

    /// <param name="games">Game folders, or null for every game.</param>
    public Task SetGamesAsync(int index, List<string>? games) => ChangeAsync(index, e => e.Games = games);

    private async Task ChangeAsync(int index, Action<ExtensionConfig> change)
    {
        var list = List.ToList();
        change(list[index]);
        Save(list);
        await SwitchToAsync(openGame);
    }

    /// <summary>Takes it out of the profile, with its settings, and deletes its folder.</summary>
    public async Task RemoveAsync(int index)
    {
        var list = List.ToList();
        var gone = list[index];
        if (ids.Remove(gone.FolderName, out var id) && profile is not null) await profile.RemoveAsync(id);
        folders.Delete(gone.FolderName);
        list.RemoveAt(index);
        Save(list);
    }

    /// <summary>Takes newer versions of store extensions, quietly: one that fails stays as it was.</summary>
    public async Task UpdateAllAsync()
    {
        if (profile is null) return;
        var updated = false;
        var list = List.ToList();
        foreach (var extension in list.Where(e => e.Store is not null))
        {
            try
            {
                if (await DownloadAsync(extension.Store!, extension.Version) is not { } manifest) continue;
                // Taken again from the same folder, it keeps its id and settings.
                ids[extension.FolderName] = await profile.AddAsync(folders.PathOf(extension.FolderName));
                extension.Version = manifest.Version;
                updated = true;
            }
            catch (Exception) { }
        }
        if (!updated) return;
        Save(list);
        await SwitchToAsync(openGame);
    }

    /// <summary>After the settings window: an extension's games follow games renamed there.</summary>
    public void FollowRenamedGames(Func<string?, string?> finalFolder)
    {
        var list = List.ToList();
        var renamed = false;
        foreach (var extension in list.Where(e => e.Games is not null))
        {
            var now = extension.Games!.Select(g => finalFolder(g) ?? g).ToList();
            if (now.SequenceEqual(extension.Games!)) continue;
            (extension.Games, renamed) = (now, true);
        }
        if (renamed) Save(list);
    }

    /// <summary>Downloads the newest version into the extension's folder. Null when there's nothing newer.</summary>
    private async Task<ExtensionManifest?> DownloadAsync(string id, string? version)
    {
        if (await store.FindNewerAsync(id, version) is not { } release) return null;
        var package = await store.DownloadAsync(release);
        ExtensionManifest? manifest = null;
        folders.Replace(id, unpacked =>
        {
            CrxFile.Unpack(package, unpacked);
            manifest = Usable(ExtensionManifest.Read(unpacked));
        });
        return manifest;
    }

    /// <exception cref="InvalidDataException">It's a Manifest V2 extension, which today's browser doesn't run.</exception>
    private static ExtensionManifest Usable(ExtensionManifest manifest) => manifest.ManifestVersion >= 3 ? manifest
        : throw new InvalidDataException($"{manifest.Name} is an older kind of extension (manifest version {manifest.ManifestVersion}), which Sidecar's browser no longer runs.");

    private IExtensionProfile RequireProfile() => profile ?? throw new InvalidDataException(Problem ?? "Extensions haven't started yet.");

    private void Save(List<ExtensionConfig> list)
    {
        settings.SaveExtensions(list);
        Changed?.Invoke();
    }
}
