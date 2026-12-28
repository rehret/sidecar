using System.Security.Cryptography;
using System.Text;

namespace Sidecar.App.Services;

/// <summary>
/// One Sidecar at a time on a browser profile: two would share its extensions and switch them for each other.
/// Starting another brings the first one's window forward instead.
/// </summary>
public sealed class SingleSidecar : IDisposable
{
    private readonly Mutex mutex;
    private readonly EventWaitHandle shown;
    private readonly RegisteredWaitHandle waiting;

    private SingleSidecar(Mutex mutex, EventWaitHandle shown, Action showWanted)
    {
        (this.mutex, this.shown) = (mutex, shown);
        waiting = ThreadPool.RegisterWaitForSingleObject(shown, (_, _) => showWanted(), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    /// <summary>This Sidecar is the one, until it's disposed; null when another has the profile, which is then asked to show itself.</summary>
    /// <param name="showWanted">Called, off the UI thread, when another Sidecar was started.</param>
    public static SingleSidecar? Claim(string profileFolder, Action showWanted)
    {
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(profileFolder).ToUpperInvariant())))[..16];
        var mutex = new Mutex(initiallyOwned: true, $@"Local\Sidecar-{key}", out var isFirst);
        var shown = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\Sidecar-show-{key}");
        if (isFirst) return new SingleSidecar(mutex, shown, showWanted);
        shown.Set();
        shown.Dispose();
        mutex.Dispose();
        return null;
    }

    public void Dispose()
    {
        waiting.Unregister(null);
        shown.Dispose();
        mutex.ReleaseMutex();
        mutex.Dispose();
    }
}
