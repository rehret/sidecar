using System.Reflection;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;
using Microsoft.Web.WebView2.Core;
using Sidecar.Core.Config;

namespace Sidecar.App.Services;

/// <summary>
/// The one WebView2 engine every web view in Sidecar runs on, started with extensions allowed. WebView2 takes
/// that only when the engine starts, and Sidecar's web view library doesn't offer it, so Sidecar starts the engine
/// itself and hands it to each view. Without it, views start their own engine as before, with no extensions.
/// </summary>
public sealed class BrowserEngine
{
    // ICoreWebView2Environment, what the web view library takes.
    private static readonly Guid EnvironmentInterface = new("b96d755e-0319-4e92-a296-23436f46a1fc");

    internal BrowserEngine() { }

    private CoreWebView2Environment? environment;
    private IntPtr pointer;
    private CoreWebView2Controller? hidden;
    private TaskCompletionSource ready = new();
    private Task settled = Task.CompletedTask;

    /// <summary>The engine, once started; null in tests and before startup.</summary>
    public static BrowserEngine? Shared { get; private set; }

    /// <summary>Why extensions can't be used, when they can't.</summary>
    public string? Problem { get; private set; }

    public bool AllowsExtensions => pointer != IntPtr.Zero;

    /// <summary>The browser's version, such as 159.0.4402.78; null without the engine.</summary>
    public string? BrowserVersion => environment?.BrowserVersionString;

    /// <summary>An extension wants one of its pages shown: one it opened itself, or one a page linked to.</summary>
    public event Action<Uri>? ExtensionPageWanted;

    /// <summary>Done once the extensions are switched for the open game; pages wait for it before they load.</summary>
    public Task Settled => settled;

    /// <summary>
    /// Starts the engine before any web view exists: each view asks for its engine as it's shown, and one started
    /// another way couldn't share the profile. Waits here, a moment at startup, so the first view already gets it.
    /// </summary>
    public static void Start()
    {
        var engine = Shared = new BrowserEngine();
        var frame = new DispatcherFrame();
        _ = engine.CreateAsync().ContinueWith(_ => Dispatcher.UIThread.Post(() => frame.Continue = false), TaskScheduler.Default);
        Dispatcher.UIThread.PushFrame(frame);
        // Pages wait for the extensions only when there are extensions to wait for.
        if (engine.AllowsExtensions) engine.settled = engine.ready.Task; else engine.ready.TrySetResult();
    }

    private async Task CreateAsync()
    {
        try
        {
            if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("WebView2 runs only on Windows.");
            environment = await CoreWebView2Environment.CreateAsync(null, AppSettings.BrowserProfileFolder, new CoreWebView2EnvironmentOptions { AreBrowserExtensionsEnabled = true });
            // Microsoft's library keeps the native engine to itself; this is the one place Sidecar reaches past it.
            var native = typeof(CoreWebView2Environment).GetProperty("_nativeICoreWebView2Environment", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(environment)
                ?? throw new InvalidOperationException("this version of WebView2's library doesn't show its engine.");
            var unknown = Marshal.GetIUnknownForObject(native);
            var asked = EnvironmentInterface;
            if (Marshal.QueryInterface(unknown, in asked, out pointer) != 0) throw new InvalidOperationException("WebView2's engine doesn't answer as one.");
        }
        catch (Exception e)
        {
            (environment, pointer) = (null, IntPtr.Zero);
            Problem = $"Extensions can't run here: {e.Message}";
        }
    }

    /// <summary>What a web view is started with: this engine, or the shared profile when there's none.</summary>
    public static void Apply(Avalonia.Platform.WindowsWebView2EnvironmentRequestedEventArgs request)
    {
        if (Shared is { AllowsExtensions: true } engine) request.ExplicitEnvironment = engine.pointer;
        else request.UserDataFolder = AppSettings.BrowserProfileFolder;
    }

    /// <summary>
    /// The profile's extensions, through a hidden view on the window: WebView2 reaches a profile only through a view.
    /// Null, with <see cref="Problem"/> saying why, when there's no engine.
    /// </summary>
    public async Task<IExtensionProfile?> AttachAsync(Window window)
    {
        if (environment is null) return null;
        try
        {
            var handle = window.TryGetPlatformHandle()?.Handle ?? throw new InvalidOperationException("the window has no handle yet.");
            hidden = await environment.CreateCoreWebView2ControllerAsync(handle);
            hidden.IsVisible = false;
            // A page opened where no web page is showing, such as by an extension's background script, goes to the panel too.
            hidden.CoreWebView2.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var address)) ShowExtensionPage(address);
            };
            window.Closed += (_, _) => hidden?.Close();
            return new WebView2ExtensionProfile(hidden.CoreWebView2.Profile);
        }
        catch (Exception e)
        {
            Problem = $"Extensions can't run here: {e.Message}";
            return null;
        }
    }

    public void ShowExtensionPage(Uri address) => Dispatcher.UIThread.Post(() => ExtensionPageWanted?.Invoke(address));

    /// <summary>Whether an address is a page of an extension's own.</summary>
    public static bool IsExtensionPage(Uri address) => address.Scheme == "chrome-extension";

    /// <summary>An engine whose switches wait for the extensions to start, as at startup, for tests.</summary>
    internal static BrowserEngine WaitingToStart(TimeSpan queueWait)
    {
        var engine = new BrowserEngine { QueueWait = queueWait };
        engine.settled = engine.ready.Task;
        return engine;
    }

    /// <summary>Pages may load: the extensions are started, or couldn't be.</summary>
    public void MarkStarted() => ready.TrySetResult();

    /// <summary>Runs after what's waiting already, and pages wait for it too.</summary>
    public Task Hold(Func<Task> work)
    {
        var next = RunAfter(settled, work);
        settled = next;
        return next;
    }

    /// <summary>How long a switch waits for the one before it; one that never finishes mustn't stop every later one.</summary>
    internal TimeSpan QueueWait { get; init; } = TimeSpan.FromSeconds(10);

    private async Task RunAfter(Task before, Func<Task> work)
    {
        try { await before.WaitAsync(QueueWait); }
        catch (Exception) { }   // what failed before was said there; one taking too long is left running
        await work();
    }
}
