using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.App.Services;
using Sidecar.Core.Config;

namespace Sidecar.App.ViewModels;

/// <summary>
/// Sidecar's updates: looked for quietly at startup and on request from settings. A newer version is said to be
/// available and downloaded on a click, or at once when Sidecar is set to download updates by itself. A downloaded
/// version is installed when Sidecar closes, or right away by restarting.
/// </summary>
public sealed partial class Updates(IUpdater updater, SettingsStore settings) : ObservableObject
{
    private Task? running;
    private bool reportsProblems;   // someone asked, so a failure is said instead of kept quiet
    private bool restartWanted;

    /// <summary>The version downloaded and waiting to be installed.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ReadyNotice), nameof(Notice), nameof(CanDownload), nameof(CanRestart))] private string? readyVersion;

    /// <summary>A newer version found, not downloaded yet.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Notice), nameof(CanDownload))] private string? availableVersion;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Notice), nameof(CanDownload))] private bool isDownloading;

    /// <summary>What the window says about a new version, with Download or Restart beside it.</summary>
    public string? Notice => ReadyNotice ?? (AvailableVersion is { } version && !IsDownloading ? $"Sidecar {version} is available." : null);

    public bool CanDownload => AvailableVersion is not null && ReadyVersion is null && !IsDownloading;
    public bool CanRestart => ReadyVersion is not null;

    /// <summary>Sidecar downloads new versions by itself, kept in settings.yaml; off unless turned on.</summary>
    public bool DownloadsByItself
    {
        get => settings.Load().Settings.DownloadUpdates;
        set
        {
            settings.SaveDownloadUpdates(value);
            OnPropertyChanged();
        }
    }

    /// <summary>What settings shows about updates.</summary>
    [ObservableProperty] private string? status;

    public string? ReadyNotice => ReadyVersion is { } version ? $"Version {version} is ready. Restart to update." : null;

    /// <summary>Restart was picked: the main window closes, which saves what's open, and the new version starts.</summary>
    public event Action? CloseWanted;

    /// <summary>The check at startup: nothing is said unless an update arrives.</summary>
    public Task CheckQuietlyAsync() => Check(reports: false);

    [RelayCommand]
    private Task CheckNow() => Check(reports: true);

    private Task Check(bool reports)
    {
        if (!updater.IsInstalled)
        {
            if (reports) Status = "This copy wasn't installed with Sidecar's installer, so it doesn't update. The installer is on the Releases page.";
            return Task.CompletedTask;
        }
        if (ReadyNotice is { } ready)
        {
            if (reports) Status = ready;
            return Task.CompletedTask;
        }
        if (reports) reportsProblems = true;
        // A check already under way, such as the download from startup, is the one to wait for.
        if (running is { IsCompleted: false }) return running;
        running = Run();
        return running;
    }

    private async Task Run()
    {
        if (reportsProblems) Status = "Checking for updates...";
        try
        {
            var version = await updater.FindNewerVersionAsync();
            if (version is null)
            {
                if (reportsProblems) Status = "Sidecar is up to date.";
                return;
            }
            AvailableVersion = version;
            if (!DownloadsByItself)
            {
                Status = Notice;
                return;
            }
            await DownloadFound();
        }
        catch (Exception e)
        {
            Status = reportsProblems ? $"Couldn't check for updates: {e.Message}" : null;
        }
        finally
        {
            reportsProblems = false;
        }
    }

    /// <summary>Downloads the version found, on a click.</summary>
    [RelayCommand]
    private Task Download()
    {
        if (!CanDownload) return running ?? Task.CompletedTask;
        running = DownloadSaying();
        return running;
    }

    private async Task DownloadSaying()
    {
        try { await DownloadFound(); }
        catch (Exception e) { Status = $"Couldn't download version {AvailableVersion}: {e.Message}"; }
    }

    private async Task DownloadFound()
    {
        Status = $"Downloading version {AvailableVersion}...";
        IsDownloading = true;
        try { await updater.DownloadAsync(); }
        finally { IsDownloading = false; }
        ReadyVersion = AvailableVersion;
        Status = ReadyNotice;
    }

    [RelayCommand]
    private void Restart()
    {
        restartWanted = true;
        CloseWanted?.Invoke();
    }

    /// <summary>As the main window closes: a downloaded version is installed once Sidecar exits.</summary>
    public void InstallOnClose()
    {
        if (ReadyVersion is null) return;
        updater.InstallAfterExit(restartWanted);
    }
}
