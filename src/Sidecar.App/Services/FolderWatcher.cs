using Avalonia.Threading;

namespace Sidecar.App.Services;

/// <summary>Says when anything in a folder changed, on the UI thread, once per burst: an editor's save is often several events.</summary>
public sealed class FolderWatcher : IDisposable
{
    private readonly FileSystemWatcher watcher;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private bool disposed;

    private FolderWatcher(string folder, Action changed)
    {
        timer.Tick += (_, _) => { timer.Stop(); changed(); };
        watcher = new FileSystemWatcher(folder)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
        };
        FileSystemEventHandler onChange = (_, _) => Dispatcher.UIThread.Post(() =>
        {
            timer.Stop();
            if (!disposed) timer.Start();
        });
        watcher.Changed += onChange;
        watcher.Created += onChange;
        watcher.Deleted += onChange;
        watcher.Renamed += (s, e) => onChange(s, e);
        watcher.EnableRaisingEvents = true;
    }

    /// <summary>Starts watching, or reports why it can't and returns null.</summary>
    public static FolderWatcher? Start(string folder, Action changed, Action<string> failed)
    {
        try { return new FolderWatcher(folder, changed); }
        catch (Exception e) when (e is IOException or ArgumentException) { failed(e.Message); return null; }
    }

    public void Dispose()
    {
        disposed = true;
        timer.Stop();
        watcher.Dispose();
    }
}
