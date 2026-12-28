using System.Collections.Specialized;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Sidecar.App.Services;
using Sidecar.App.Services.Pictures;
using Sidecar.App.ViewModels;
using Sidecar.Core.Config;

namespace Sidecar.App.Controls;

/// <summary>
/// Holds one NativeWebView per page that was opened and shows only the selected one. They stay in the
/// visual tree, so switching tabs never tears a page down and reloads it.
/// </summary>
public sealed class PageHost : Panel
{
    public static readonly StyledProperty<IReadOnlyList<PageViewModel>?> PagesProperty =
        AvaloniaProperty.Register<PageHost, IReadOnlyList<PageViewModel>?>(nameof(Pages));

    public static readonly StyledProperty<PageViewModel?> SelectedPageProperty =
        AvaloniaProperty.Register<PageHost, PageViewModel?>(nameof(SelectedPage));

    private const string SearchMessage = "sidecar:search";

    /// <summary>
    /// Says where the page is. Keys typed in a page go to the page, so it's also asked to pass Ctrl+K on.
    /// Frames inside a page, such as an embedded map, keep theirs.
    /// </summary>
    private const string StateScript = $$"""
        (() => {
          if (!window.__sidecarKeys) {
            window.__sidecarKeys = true;
            {{SearchBox.RememberScript}}
            window.addEventListener("keydown", e => {
              if (!e.ctrlKey || e.altKey || e.shiftKey || e.metaKey || e.key.toLowerCase() !== "k") return;
              e.preventDefault();
              e.stopImmediatePropagation();
              if (typeof window.invokeCSharpAction === "function") window.invokeCSharpAction("{{SearchMessage}}");
              else window.chrome?.webview?.postMessage("{{SearchMessage}}");
            }, true);
          }
          return location.href;
        })()
        """;

    /// <summary>Ctrl+K was typed in the page that's shown.</summary>
    public event Action? SearchWanted;

    /// <summary>A search box was picked to look names up with. Says what the page answered about it.</summary>
    public event Action<string?>? SearchChosen;

    /// <summary>Whether a card's page has no picture yet: how often it was asked for again, or null when none is wanted.</summary>
    public Func<string, int?>? PictureWanted { get; set; }

    /// <summary>A card's page was kept a picture of.</summary>
    public event Action? PictureTaken;

    /// <summary>How long a page waits for the extensions before it loads anyway.</summary>
    private static readonly TimeSpan SwitchWait = TimeSpan.FromSeconds(10);

    private readonly Dictionary<PageViewModel, NativeWebView> views = [];
    private Task? waitedOut;   // a switch that took too long, which pages stop waiting for
    private readonly DispatcherTimer addressTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    public PageHost() => addressTimer.Tick += (_, _) => _ = RefreshState();

    public IReadOnlyList<PageViewModel>? Pages { get => GetValue(PagesProperty); set => SetValue(PagesProperty, value); }
    public PageViewModel? SelectedPage { get => GetValue(SelectedPageProperty); set => SetValue(SelectedPageProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PagesProperty)
        {
            if (change.OldValue is INotifyCollectionChanged oldList) oldList.CollectionChanged -= OnPagesChanged;
            if (change.NewValue is INotifyCollectionChanged newList) newList.CollectionChanged += OnPagesChanged;
            Sync();
        }
        else if (change.Property == SelectedPageProperty || change.Property == IsVisibleProperty) ShowSelected();
    }

    private void OnPagesChanged(object? sender, NotifyCollectionChangedEventArgs e) => Sync();

    private void Sync()
    {
        var wanted = Pages ?? [];
        foreach (var gone in views.Keys.Except(wanted).ToList())
        {
            Children.Remove(views[gone]);
            views.Remove(gone);
            visits.Remove(gone);
        }
        foreach (var page in wanted.Where(p => p is { Icon: null, IsLinked: false, IsCard: false })) page.Icon = LoadIcon(icons.FindIcon(page.Url));
        ShowSelected();
    }

    /// <summary>A page loads when it's first in view, not before.</summary>
    private void ShowSelected()
    {
        // The open game's extensions are switched on first, so a page never loads with another game's.
        if (BrowserEngine.Shared?.Settled is { IsCompleted: false } switching && switching != waitedOut)
        {
            _ = switching.WaitAsync(SwitchWait).ContinueWith(waited =>
            {
                if (waited.Exception?.InnerException is TimeoutException) waitedOut = switching;
                Dispatcher.UIThread.Post(ShowSelected);
            }, TaskScheduler.Default);
            foreach (var (open, shown) in views) shown.IsVisible = ReferenceEquals(open, SelectedPage);
            return;
        }
        if (IsVisible && SelectedPage is { IsCard: false } page && !views.ContainsKey(page) && Pages?.Contains(page) == true)
        {
            var view = CreateView(page.Current);
            view.Background = Brushes.White;   // what browsers put behind a page that sets no color of its own
            var visit = visits[page] = new Visit { Asked = page.Current };
            page.Going += uri =>
            {
                if (!views.TryGetValue(page, out var open) || open != view) return;
                (visit.Asked, visit.Landed) = (uri, null);
                open.Navigate(uri);
            };
            void AddMenu() => visit.HasMenu = visit.HasMenu || PageMenu.AddToTextBoxes(view, SearchBox.MenuText, () => _ = ChooseSearch(view));
            view.NavigationStarted += (_, _) =>
            {
                Track(page, view);
                AddMenu();
                (visit.IsLoaded, visit.IsRefused, visit.At) = (false, false, null);
            };
            view.NavigationCompleted += (_, e) =>
            {
                Track(page, view);
                AddMenu();
                (visit.IsLoaded, visit.IsRefused, visit.At) = (e.IsSuccess, !e.IsSuccess, null);
                if (!e.IsSuccess) return;
                visit.Landed ??= page.Current;
                _ = TakeIcon(page, view);
            };
            view.WebMessageReceived += (_, e) => { if (e.Body == SearchMessage && IsVisible && SelectedPage == page) SearchWanted?.Invoke(); };
            views[page] = view;
            Children.Add(view);
        }
        foreach (var (open, view) in views) view.IsVisible = ReferenceEquals(open, SelectedPage);
    }

    private async Task ChooseSearch(NativeWebView view)
    {
        try { SearchChosen?.Invoke(await view.InvokeScript(SearchBox.Script)); }
        catch (Exception) { }   // closing
    }

    /// <summary>What's known of a view: where it is, as far as taking a picture of it goes, and what was added to it.</summary>
    private sealed class Visit   // addresses compare as text: to a Uri, #a and #b are the same
    {
        /// <summary>The address it was sent to, and where that led.</summary>
        public Uri Asked = null!;
        public Uri? Landed;
        /// <summary>Its last page loaded, or didn't: one that a site refuses, or puts a check in front of. Neither while it loads, which ads can make last.</summary>
        public bool IsLoaded, IsRefused;
        public Uri? At;
        public DateTime Since;
        public (string, int)? Tried;
        public bool HasMenu;
    }

    private readonly Dictionary<PageViewModel, Visit> visits = [];
    private static readonly TimeSpan Settled = TimeSpan.FromSeconds(3), LongEnough = TimeSpan.FromSeconds(8);
    private bool takingPicture;

    /// <summary>Takes a picture for the card whose own page this is, once it has been there for a moment.</summary>
    private async Task TakePicture(PageViewModel page, NativeWebView view)
    {
        if (!visits.TryGetValue(page, out var visit)) return;
        if (visit.At?.AbsoluteUri != page.Current.AbsoluteUri) (visit.At, visit.Since) = (page.Current, DateTime.UtcNow);
        if (takingPicture || visit.IsRefused || !IsEffectivelyVisible || DateTime.UtcNow - visit.Since < (visit.IsLoaded ? Settled : LongEnough)) return;
        visit.Landed ??= page.Current;
        // A site can send a card's address on to another of its own.
        var sentOn = page.Current.AbsoluteUri == visit.Landed?.AbsoluteUri && SiteIcons.ReadSiteName(visit.Asked) == SiteIcons.ReadSiteName(page.Current);
        var address = PagePictures.RemoveTextFragment((sentOn ? visit.Asked : page.Current).AbsoluteUri);
        if (PictureWanted?.Invoke(address) is not { } asked || visit.Tried == (address, asked)) return;
        takingPicture = true;
        try
        {
            if (await view.InvokeScript(PageLayoutScript.Script) is not { } answer || answer.Trim('"').Length == 0) return;   // still loading
            visit.Tried = (address, asked);
            var shown = page.Current;
            if (await PageSnapshot.TakeSnapshot(view) is not { } snapshot || page.Current.AbsoluteUri != shown.AbsoluteUri || visit.IsRefused) return;
            if (await PagePictures.ForThisMachine.TakePicture(address, answer, snapshot, picture => Load(view, picture))) PictureTaken?.Invoke();
        }
        catch (Exception) { }   // closing; the card does without
        finally { takingPicture = false; }
    }

    private static async Task<byte[]?> Load(NativeWebView view, string picture)
    {
        for (var tries = 0; tries < 20; tries++, await Task.Delay(250))
            if (await view.InvokeScript(PageLayoutScript.LoadScript(picture)) is { } answer && answer.Trim('"').Length > 0) return PageLayoutScript.ReadLoadedPicture(answer);
        return null;
    }

    private readonly SiteIcons icons = SiteIcons.ForThisMachine;

    private static Bitmap? LoadIcon(string? path)
    {
        if (path is null) return null;
        try
        {
            using var file = File.OpenRead(path);
            return new Bitmap(file);
        }
        catch (Exception) { return null; }   // whatever is wrong with it, the globe will do
    }

    private static bool CanShow(byte[] data)
    {
        try
        {
            if (ImageSize.ReadSize(data) is not { Width: > 1 and <= 1024, Height: > 1 and <= 1024 }) return false;
            using var image = new Bitmap(new MemoryStream(data));
            return true;
        }
        catch (Exception) { return false; }
    }

    /// <summary>Takes over the site's icon while its page is open, unless the page has led to another site.</summary>
    private async Task TakeIcon(PageViewModel page, NativeWebView view)
    {
        if (page.IsLinked || SiteIcons.ReadSiteName(page.Current) != SiteIcons.ReadSiteName(page.Url) || !icons.TryClaimFetch(page.Url)) return;
        string? named = null;
        try { named = await view.InvokeScript(SiteIcons.Script); }
        catch (Exception) { }   // closing; the usual address may still work
        if (SiteIcons.ReadAnsweringPage(named) is { } from && SiteIcons.ReadSiteName(from) != SiteIcons.ReadSiteName(page.Url)) named = null;   // it led elsewhere meanwhile
        async Task<byte[]?> Draw(Uri icon)
        {
            try
            {
                for (var tries = 0; tries < 20; tries++, await Task.Delay(250))
                    if (await view.InvokeScript(SiteIcons.DrawScript(icon)) is { } answer && answer.Trim('"').Length > 0) return SiteIcons.ReadDrawnIcon(answer);
            }
            catch (Exception) { }   // closing
            return null;
        }
        if (await icons.FetchIcon(page.Url, named, CanShow, Draw) is not { } path || LoadIcon(path) is not { } icon) return;
        foreach (var same in (Pages ?? []).Where(p => !p.IsLinked && SiteIcons.ReadSiteName(p.Url) == SiteIcons.ReadSiteName(page.Url))) same.Icon = icon;
    }

    private NativeWebView? Current => SelectedPage is { } page && views.TryGetValue(page, out var view) ? view : null;

    public void GoBack() => Current?.GoBack();
    public void GoForward() => Current?.GoForward();
    public void Reload() => Current?.Refresh();
    public void GoHome() { if (SelectedPage is { } page) Current?.Navigate(page.Url); }

    /// <summary>The selected page's own title, or null when it has none or isn't ready.</summary>
    public Task<string?> PageTitle() => Ask("document.title");

    /// <summary>The text that's selected on the page.</summary>
    public Task<string?> Highlighted() => Ask("String(window.getSelection() ?? '').slice(0, 5000)");

    private async Task<string?> Ask(string script)
    {
        if (Current is not { } view) return null;
        try
        {
            var answer = await view.InvokeScript(script);
            if (answer is ['"', ..]) answer = JsonSerializer.Deserialize<string>(answer);
            return string.IsNullOrWhiteSpace(answer) || answer == "null" ? null : answer.Trim();
        }
        catch (Exception) { return null; }   // not ready, or closing
    }

    /// <summary>
    /// Re-reads where the selected page is. Many wikis and maps change address without loading,
    /// which raises no navigation event and doesn't update Source, so ask the page itself.
    /// </summary>
    public async Task RefreshState()
    {
        if (SelectedPage is not { } page || Current is not { } view) return;
        try
        {
            var address = (await view.InvokeScript(StateScript))?.Trim('"');
            if (!views.TryGetValue(page, out var still) || still != view) return;   // removed meanwhile
            if (address is not null && GameLibrary.IsWebUrl(address)) page.Current = new Uri(address);
            page.CanGoBack = view.CanGoBack;
            page.CanGoForward = view.CanGoForward;
            _ = TakePicture(page, view);
        }
        catch (Exception) { }   // not ready yet, or closing; the next tick asks again
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        addressTimer.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        addressTimer.Stop();
        base.OnDetachedFromVisualTree(e);
    }

    private static void Track(PageViewModel page, NativeWebView view)
    {
        if (GameLibrary.IsWebUrl(view.Source?.ToString() ?? "")) page.Current = view.Source!;
        page.CanGoBack = view.CanGoBack;
        page.CanGoForward = view.CanGoForward;
    }

    /// <summary>A web view on Sidecar's one shared browser profile.</summary>
    /// <param name="openElsewhere">Where pages it opens in a new window go; none opens them in the same view, or an extension's own page where extension pages go.</param>
    public static NativeWebView CreateView(Uri url, Action<Uri>? openElsewhere = null)
    {
        var view = new NativeWebView { Source = url };
        view.EnvironmentRequested += (_, e) =>
        {
            if (e is WindowsWebView2EnvironmentRequestedEventArgs webView2) BrowserEngine.Apply(webView2);
        };
        // Links that would open a new window load in the same tab instead.
        view.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            if (e.Request is not { } target) return;
            if (openElsewhere is not null)
            {
                openElsewhere(target);
                return;
            }
            // An extension's own page goes where list links open, not over the game's page.
            var isElsewhere = BrowserEngine.IsExtensionPage(target) && !BrowserEngine.IsExtensionPage(view.Source ?? url) && BrowserEngine.Shared is not null;
            if (isElsewhere) BrowserEngine.Shared!.ShowExtensionPage(target);
            else view.Navigate(target);
        };
        return view;
    }
}
