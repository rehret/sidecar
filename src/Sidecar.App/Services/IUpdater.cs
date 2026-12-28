namespace Sidecar.App.Services;

/// <summary>Where Sidecar's new versions come from, and how one is installed. It remembers the version it found last.</summary>
public interface IUpdater
{
    /// <summary>Sidecar came from its installer or portable zip, so it can update. A copy run from source can't.</summary>
    bool IsInstalled { get; }

    /// <summary>The newest full release's version, when it's newer than this copy; null when this copy is up to date.</summary>
    Task<string?> FindNewerVersionAsync();

    /// <summary>Downloads the version found last.</summary>
    Task DownloadAsync();

    /// <summary>Installs the version downloaded once Sidecar has exited, then starts it again if asked.</summary>
    void InstallAfterExit(bool restart);
}
