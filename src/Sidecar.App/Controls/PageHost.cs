using System.Collections.Specialized;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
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

    private readonly Dictionary<PageViewModel, NativeWebView> views = [];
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
        }
        ShowSelected();
    }

    /// <summary>A page loads when it's first in view, not before.</summary>
    private void ShowSelected()
    {
        if (IsVisible && SelectedPage is { } page && !views.ContainsKey(page) && Pages?.Contains(page) == true)
        {
            var view = CreateView(page.Current);
            view.Background = Brushes.White;   // what browsers put behind a page that sets no color of its own
            page.Going += uri => { if (views.TryGetValue(page, out var open) && open == view) open.Navigate(uri); };
            view.NavigationStarted += (_, _) => Track(page, view);
            view.NavigationCompleted += (_, _) => Track(page, view);
            views[page] = view;
            Children.Add(view);
        }
        foreach (var (open, view) in views) view.IsVisible = ReferenceEquals(open, SelectedPage);
    }

    private NativeWebView? Current => SelectedPage is { } page && views.TryGetValue(page, out var view) ? view : null;

    public void GoBack() => Current?.GoBack();
    public void GoForward() => Current?.GoForward();
    public void Reload() => Current?.Refresh();
    public void GoHome() { if (SelectedPage is { } page) Current?.Navigate(page.Url); }

    /// <summary>The selected page's own title, or null when it has none or isn't ready.</summary>
    public async Task<string?> PageTitle()
    {
        if (Current is not { } view) return null;
        try
        {
            var answer = await view.InvokeScript("document.title");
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
            var address = (await view.InvokeScript("location.href"))?.Trim('"');
            if (!views.TryGetValue(page, out var still) || still != view) return;   // removed meanwhile
            if (address is not null && GameLibrary.IsWebUrl(address)) page.Current = new Uri(address);
            page.CanGoBack = view.CanGoBack;
            page.CanGoForward = view.CanGoForward;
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
    public static NativeWebView CreateView(Uri url)
    {
        var view = new NativeWebView { Source = url };
        view.EnvironmentRequested += (_, e) =>
        {
            if (e is WindowsWebView2EnvironmentRequestedEventArgs webView2)
                webView2.UserDataFolder = AppSettings.BrowserProfileFolder;
        };
        // Links that would open a new window load in the same tab instead.
        view.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            if (e.Request is { } target) view.Navigate(target);
        };
        return view;
    }
}
