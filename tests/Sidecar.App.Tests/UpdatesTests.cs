using Sidecar.App.Services;
using Sidecar.App.ViewModels;

namespace Sidecar.App.Tests;

public sealed class UpdatesTests
{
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
        var updates = new Updates(updater);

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
        var updates = new Updates(updater);

        await updates.CheckQuietlyAsync();

        Assert.Equal(1, updater.Downloads);
        Assert.Equal("Version 0.2.0 is ready. Restart to update.", updates.ReadyNotice);
        Assert.Equal(updates.ReadyNotice, updates.Status);
    }

    [Fact]
    public async Task Up_to_date_is_said_only_when_asked()
    {
        var updates = new Updates(new FakeUpdater());

        await updates.CheckQuietlyAsync();
        Assert.Null(updates.Status);
        await updates.CheckNowCommand.ExecuteAsync(null);

        Assert.Equal("Sidecar is up to date.", updates.Status);
    }

    [Fact]
    public async Task A_failure_at_startup_is_quiet_and_one_asked_for_is_said()
    {
        var updates = new Updates(new FakeUpdater { Fails = new HttpRequestException("No connection") });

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
        var updates = new Updates(updater);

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
        var updates = new Updates(new FakeUpdater { Newer = "0.2.0", Download = download });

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
        var updates = new Updates(updater);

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
        var updates = new Updates(updater);
        var closes = 0;
        updates.CloseWanted += () => closes++;
        await updates.CheckQuietlyAsync();

        updates.RestartCommand.Execute(null);
        updates.InstallOnClose();   // what the window does as it closes

        Assert.Equal(1, closes);
        Assert.True(updater.InstalledWithRestart);
    }
}
