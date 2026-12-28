using Sidecar.App.Services;
using Sidecar.App.ViewModels;
using Sidecar.Core.Config;

namespace Sidecar.App.Tests;

public sealed class UpdatesTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("sidecar-updates").FullName;

    public void Dispose() => Directory.Delete(folder, true);

    /// <summary>Updates as set in settings: downloading by itself, unless said otherwise.</summary>
    private Updates Create(FakeUpdater updater, bool downloadsByItself = true)
    {
        var store = new SettingsStore(Path.Combine(folder, "settings.yaml"));
        store.SaveDownloadUpdates(downloadsByItself);
        return new Updates(updater, store);
    }

    private sealed class FakeUpdater : IUpdater
    {
        public bool IsInstalled { get; set; } = true;
        public string? Newer { get; set; }
        public Exception? Fails { get; set; }
        public TaskCompletionSource? Download { get; set; }   // set to hold the download open
        public int Looks { get; private set; }
        public int Downloads { get; private set; }
        public bool? InstalledWithRestart { get; private set; }

        public Task<string?> FindNewerVersionAsync()
        {
            Looks++;
            return Fails is { } e ? Task.FromException<string?>(e) : Task.FromResult(Newer);
        }

        public Task DownloadAsync()
        {
            Downloads++;
            return Download?.Task ?? Task.CompletedTask;
        }

        public void InstallAfterExit(bool restart) => InstalledWithRestart = restart;
    }

    [Fact]
    public async Task A_copy_not_installed_never_looks_and_says_why_when_asked()
    {
        var updater = new FakeUpdater { IsInstalled = false, Newer = "0.2.0" };
        var updates = Create(updater);

        await updates.CheckQuietlyAsync();
        Assert.Null(updates.Status);
        await updates.CheckNowCommand.ExecuteAsync(null);

        Assert.Equal(0, updater.Looks);
        Assert.Contains("wasn't installed", updates.Status);
        Assert.Null(updates.ReadyNotice);
    }

    [Fact]
    public async Task A_newer_version_is_downloaded_at_startup_and_offered()
    {
        var updater = new FakeUpdater { Newer = "0.2.0" };
        var updates = Create(updater);

        await updates.CheckQuietlyAsync();

        Assert.Equal(1, updater.Downloads);
        Assert.Equal("Version 0.2.0 is ready. Restart to update.", updates.ReadyNotice);
        Assert.Equal(updates.ReadyNotice, updates.Status);
    }

    [Fact]
    public async Task Up_to_date_is_said_only_when_asked()
    {
        var updates = Create(new FakeUpdater());

        await updates.CheckQuietlyAsync();
        Assert.Null(updates.Status);
        await updates.CheckNowCommand.ExecuteAsync(null);

        Assert.Equal("Sidecar is up to date.", updates.Status);
    }

    [Fact]
    public async Task A_failure_at_startup_is_quiet_and_one_asked_for_is_said()
    {
        var updates = Create(new FakeUpdater { Fails = new HttpRequestException("No connection") });

        await updates.CheckQuietlyAsync();
        Assert.Null(updates.Status);
        await updates.CheckNowCommand.ExecuteAsync(null);

        Assert.Equal("Couldn't check for updates: No connection", updates.Status);
        Assert.Null(updates.ReadyNotice);
    }

    [Fact]
    public async Task Asking_during_the_startup_download_waits_for_it_instead_of_starting_another()
    {
        var download = new TaskCompletionSource();
        var updater = new FakeUpdater { Newer = "0.2.0", Download = download };
        var updates = Create(updater);

        var startup = updates.CheckQuietlyAsync();
        var asked = updates.CheckNowCommand.ExecuteAsync(null);
        Assert.Equal("Downloading version 0.2.0...", updates.Status);
        download.SetResult();
        await Task.WhenAll(startup, asked);

        Assert.Equal(1, updater.Looks);
        Assert.Equal(1, updater.Downloads);
        Assert.Equal("Version 0.2.0 is ready. Restart to update.", updates.Status);
    }

    [Fact]
    public async Task A_failed_startup_download_is_said_when_someone_asked_meanwhile()
    {
        var download = new TaskCompletionSource();
        var updates = Create(new FakeUpdater { Newer = "0.2.0", Download = download });

        var startup = updates.CheckQuietlyAsync();
        var asked = updates.CheckNowCommand.ExecuteAsync(null);
        download.SetException(new IOException("Disk full"));
        await Task.WhenAll(startup, asked);

        Assert.Equal("Couldn't check for updates: Disk full", updates.Status);
    }

    [Fact]
    public async Task Closing_installs_a_downloaded_version_without_restarting()
    {
        var updater = new FakeUpdater { Newer = "0.2.0" };
        var updates = Create(updater);

        updates.InstallOnClose();
        Assert.Null(updater.InstalledWithRestart);
        await updates.CheckQuietlyAsync();
        updates.InstallOnClose();

        Assert.False(updater.InstalledWithRestart);
    }

    [Fact]
    public async Task Restart_closes_the_window_and_starts_the_new_version()
    {
        var updater = new FakeUpdater { Newer = "0.2.0" };
        var updates = Create(updater);
        var closes = 0;
        updates.CloseWanted += () => closes++;
        await updates.CheckQuietlyAsync();

        updates.RestartCommand.Execute(null);
        updates.InstallOnClose();   // what the window does as it closes

        Assert.Equal(1, closes);
        Assert.True(updater.InstalledWithRestart);
    }

    [Fact]
    public async Task Off_by_default_a_newer_version_is_said_and_downloaded_only_on_a_click()
    {
        var updater = new FakeUpdater { Newer = "0.3.0" };
        var updates = new Updates(updater, new SettingsStore(Path.Combine(folder, "settings.yaml")));
        Assert.False(updates.DownloadsByItself);

        await updates.CheckQuietlyAsync();

        Assert.Equal(0, updater.Downloads);
        Assert.Equal("Sidecar 0.3.0 is available.", updates.Notice);
        Assert.True(updates.CanDownload);
        Assert.False(updates.CanRestart);

        await updates.DownloadCommand.ExecuteAsync(null);

        Assert.Equal(1, updater.Downloads);
        Assert.Equal("Version 0.3.0 is ready. Restart to update.", updates.Notice);
        Assert.False(updates.CanDownload);
        Assert.True(updates.CanRestart);
    }

    [Fact]
    public async Task A_failed_download_on_a_click_is_said_and_can_be_tried_again()
    {
        var updater = new FakeUpdater { Newer = "0.3.0", Download = new TaskCompletionSource() };
        var updates = Create(updater, downloadsByItself: false);
        await updates.CheckQuietlyAsync();

        var downloading = updates.DownloadCommand.ExecuteAsync(null);
        Assert.False(updates.CanDownload);
        updater.Download.SetException(new HttpRequestException("No connection"));
        await downloading;

        Assert.Equal("Couldn't download version 0.3.0: No connection", updates.Status);
        Assert.True(updates.CanDownload);
    }

    [Fact]
    public void Downloading_by_itself_is_kept_in_settings()
    {
        var store = new SettingsStore(Path.Combine(folder, "settings.yaml"));
        var updates = new Updates(new FakeUpdater(), store);

        updates.DownloadsByItself = true;
        Assert.True(store.Load().Settings.DownloadUpdates);
        updates.DownloadsByItself = false;
        Assert.DoesNotContain("downloadUpdates", File.ReadAllText(Path.Combine(folder, "settings.yaml")));
    }
}
