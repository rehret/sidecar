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
        Manager.WaitExitThenApplyUpdates(found.TargetFullRelease, silent: true, restart: restart, RestartArguments(Environment.GetCommandLineArgs()[1..]));
    }

    /// <summary>
    /// What the new version starts with: the same options, so --settings keeps its setup. --game is left out:
    /// it starts that game's apps, and they're running already. The new version opens the last game instead.
    /// </summary>
    public static string[] RestartArguments(string[] args)
    {
        var kept = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            var isGame = string.Equals(args[i], "--game", StringComparison.OrdinalIgnoreCase);
            if (isGame) i++;   // and the folder after it
            else kept.Add(args[i]);
        }
        return [.. kept];
    }

    private UpdateManager Manager => manager.Value ?? throw new InvalidOperationException("Velopack wasn't started, so Sidecar can't update.");

    /// <summary>Null when Velopack can't tell where Sidecar is installed, such as when VelopackApp.Build().Run() never ran, as in tests.</summary>
    private static UpdateManager? Start()
    {
        try
        {
            // Pre-releases, the rolling build included, are never offered.
            return new UpdateManager(new GithubSource(Repository, accessToken: null, prerelease: false));
        }
        catch (Exception)
        {
            // Not started, or Velopack can't read where Sidecar is installed: either way it can't update.
            return null;
        }
    }
}
