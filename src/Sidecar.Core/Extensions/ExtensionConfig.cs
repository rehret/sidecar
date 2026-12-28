namespace Sidecar.Core.Extensions;

/// <summary>A browser extension in settings.yaml: where it came from, and the games it's on in.</summary>
public sealed class ExtensionConfig
{
    public string Name { get; set; } = "";

    /// <summary>Its Chrome Web Store id, for one added from the store. It names its folder too.</summary>
    public string? Store { get; set; }

    /// <summary>Its folder's name under the extensions folder, for one added from a folder.</summary>
    public string? Folder { get; set; }

    public string? Version { get; set; }

    /// <summary>Switched off everywhere.</summary>
    public bool Off { get; set; }

    /// <summary>The game folders it's on in; null for every game.</summary>
    public List<string>? Games { get; set; }

    /// <summary>The folder it's kept in, under the extensions folder. It never changes, since the extension's id comes from it.</summary>
    public string FolderName => Store ?? Folder ?? "";

    /// <summary>Whether it runs while a game is open; with no game open, only those for every game do.</summary>
    public bool IsOnFor(string? gameFolder)
    {
        if (Off) return false;
        if (Games is null) return true;
        return gameFolder is not null && Games.Contains(gameFolder, StringComparer.OrdinalIgnoreCase);
    }
}
