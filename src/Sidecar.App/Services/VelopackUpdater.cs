using Velopack;
using Velopack.Sources;

namespace Sidecar.App.Services;

/// <summary>Updates from the full releases on GitHub, through Velopack.</summary>
public sealed class VelopackUpdater : IUpdater
{
    /// <summary>Every installed copy looks here, so moving or renaming the repository strands them.</summary>
    public const string Repository = "https://github.com/rehret/sidecar";

    private readonly Lazy<UpdateManager?> manager = new(Start);
    private UpdateInfo? found;

    public bool IsInstalled => manager.Value?.IsInstalled == true;

    public async Task<string?> FindNewerVersionAsync()
    {
        found = await Manager.CheckForUpdatesAsync();
        return found?.TargetFullRelease.Version.ToString();
    }

    public Task DownloadAsync() => found is null ? Task.CompletedTask : Manager.DownloadUpdatesAsync(found);

    public void InstallAfterExit(bool restart)
    {
        if (found is null) return;
        // Velopack's Update.exe waits up to 60 seconds for Sidecar to exit, then installs.
        Manager.WaitExitThenApplyUpdates(found.TargetFullRelease, silent: true, restart: restart);
    }

    private UpdateManager Manager => manager.Value ?? throw new InvalidOperationException("Velopack wasn't started, so Sidecar can't update.");

    /// <summary>Null when VelopackApp.Build().Run() never ran, as in tests: then Velopack can't tell where Sidecar is installed.</summary>
    private static UpdateManager? Start()
    {
        try
        {
            // Pre-releases, the rolling build included, are never offered.
            return new UpdateManager(new GithubSource(Repository, accessToken: null, prerelease: false));
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }
}
