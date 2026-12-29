using Sidecar.App.Services;
using Sidecar.App.Services.Dialogs;
using Sidecar.Core.Config;
using Sidecar.Core.IO;
using Sidecar.Core.Sharing;

namespace Sidecar.App.ViewModels.Settings;

/// <summary>Sharing a game as a .sidecar file, and bringing one in: the questions asked on the way, and what's said after.</summary>
public sealed class GameSharing(IQuestions questions, IFilePickers filePickers, ISettingsDialogs settingsDialogs, BrowserExtensions? extensions, Func<DateOnly> today)
{
    /// <summary>Asks what to share and where to save it, then writes the file.</summary>
    public async Task ShareAsync(ReadableGame game)
    {
        GameShare share;
        IReadOnlyList<SharePart> parts;
        try
        {
            share = GameShare.Read(game.FolderPath, StoreExtensionsFor(game.FolderName));
            parts = share.Parts;
        }
        catch (Exception e) when (IsFileTrouble(e))
        {
            await questions.Inform("Can't share it", e.Message);
            return;
        }
        var chosen = await settingsDialogs.ChooseShareParts($"Share {game.DisplayName}", "Tick what goes in the file. Apps and playthroughs never go; extensions go only by their store id.", parts, "Save...");
        if (chosen is null) return;
        var file = await filePickers.PickShareDestination("Save the shared game", FileNames.FromTitle(game.DisplayName) + ".sidecar");
        if (file is null) return;
        try { share.Write(file, chosen); }
        catch (Exception e) when (IsFileTrouble(e))
        {
            await questions.Inform("Can't share it", $"Couldn't write {Path.GetFileName(file)}: {e.Message}");
            return;
        }
        await questions.Inform("Shared", $"{Path.GetFileName(file)} is ready to send. Whoever gets it opens it with Add a shared game, in Sidecar's settings.");
    }

    /// <summary>Asks for a file, the game it goes into and what comes in, then adds it. Returns the game's folder name, or null when nothing was added.</summary>
    /// <param name="games">The person's games, by folder name and display name.</param>
    public async Task<string?> AddSharedAsync(string configFolder, IReadOnlyList<(string Folder, string Name)> games)
    {
        var file = await filePickers.PickSharedGame("Open a shared game");
        if (file is null) return null;
        SharedGame shared;
        try { shared = SharedGame.Open(file, Path.Combine(Path.GetTempPath(), "Sidecar", "shared-" + Guid.NewGuid().ToString("N"))); }
        catch (Exception e) when (IsFileTrouble(e))
        {
            await questions.Inform("Can't open it", e.Message);
            return null;
        }
        using (shared) return await AddAsync(shared, configFolder, games);
    }

    private async Task<string?> AddAsync(SharedGame shared, string configFolder, IReadOnlyList<(string Folder, string Name)> games)
    {
        var sameName = games.FirstOrDefault(g => string.Equals(g.Name, shared.Name, StringComparison.CurrentCultureIgnoreCase)).Folder;
        if (await settingsDialogs.ChooseSharedGameTarget(shared.Name, games, sameName) is not { } target) return null;
        GameMerge merge;
        IReadOnlyList<SharePart> parts;
        try
        {
            merge = new GameMerge(shared, configFolder, target.Folder, IsInstalled);
            parts = merge.Parts;
        }
        catch (Exception e) when (IsFileTrouble(e))
        {
            await questions.Inform("Can't open it", e.Message);
            return null;
        }
        var into = games.FirstOrDefault(g => g.Folder == target.Folder).Name;
        if (parts.All(p => p.IsAlreadyHere))
        {
            await questions.Inform("Nothing new", $"{into} has everything in this file already.");
            return null;
        }
        var title = target.Folder is null ? $"Add {shared.Name}" : $"Add to {into}";
        var chosen = await settingsDialogs.ChooseShareParts(title, "Tick what comes in. What the game has already stays as it is.", parts, "Add");
        if (chosen is null) return null;
        string folder;
        try { folder = merge.Apply(chosen, today()); }
        catch (Exception e) when (IsFileTrouble(e) || e is ArgumentException or GameChangedException)
        {
            await questions.Inform("Couldn't add all of it", $"Something went wrong partway, so some of it may be in: {e.Message}");
            return target.Folder;
        }
        var said = new List<string>([.. shared.LeftOut, .. merge.Skipped]);
        foreach (var extension in chosen.Where(c => c.Kind == SharePartKind.Extensions))
            said.Add(await AddExtensionAsync(extension, folder));
        if (said.Count > 0) await questions.Inform(title, string.Join("\n", said));
        return folder;
    }

    /// <summary>Downloads it from the Chrome Web Store, on for this game only. Says how that went.</summary>
    private async Task<string> AddExtensionAsync(ShareItem extension, string folder)
    {
        if (extensions is null) return $"{extension.Label} wasn't added: extensions aren't running.";
        try
        {
            var added = await extensions.AddFromStoreAsync(extension.Key, [folder]);
            return $"{added.Name} is added from the Chrome Web Store.";
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return $"Couldn't add {extension.Label}: {e.Message}";
        }
    }

    /// <summary>A file that can't be read or written, or YAML in one of them that has a mistake.</summary>
    private static bool IsFileTrouble(Exception e) =>
        e is IOException or UnauthorizedAccessException or SharedGameException or Core.Yaml.YamlPatchException or YamlDotNet.Core.YamlException;

    private bool IsInstalled(string id) => extensions?.List.Any(e => string.Equals(e.Store, id, StringComparison.OrdinalIgnoreCase)) == true;

    /// <summary>The store extensions on for the game, every-game ones included.</summary>
    private IReadOnlyList<SharedExtension> StoreExtensionsFor(string folder) =>
        extensions?.List.Where(e => e.Store is not null && e.IsOnFor(folder)).Select(e => new SharedExtension(e.Store!, e.Name)).ToList() ?? [];
}
