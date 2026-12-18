using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Sidecar.App.ViewModels;
using Sidecar.Core.Config;

namespace Sidecar.App.Controls;

/// <summary>
/// Holds one NativeWebView per page and shows only the selected one. All views stay in the
/// visual tree, so switching tabs never tears a page down and reloads it.
/// </summary>
public sealed class PageHost : Panel
{
    public static readonly StyledProperty<IReadOnlyList<PageViewModel>?> PagesProperty =
        AvaloniaProperty.Register<PageHost, IReadOnlyList<PageViewModel>?>(nameof(Pages));

    public static readonly StyledProperty<PageViewModel?> SelectedPageProperty =
        AvaloniaProperty.Register<PageHost, PageViewModel?>(nameof(SelectedPage));

    private readonly Dictionary<PageViewModel, NativeWebView> views = [];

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
        else if (change.Property == SelectedPageProperty) UpdateVisibility();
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
        foreach (var page in wanted.Where(p => !views.ContainsKey(p)))
        {
            var view = CreateView(page.Url);
            view.NavigationStarted += (_, _) => Track(page, view);
            view.NavigationCompleted += (_, _) => Track(page, view);
            views[page] = view;
            Children.Add(view);
        }
        UpdateVisibility();
    }

    private void UpdateVisibility()
    {
        foreach (var (page, view) in views) view.IsVisible = ReferenceEquals(page, SelectedPage);
    }

    private NativeWebView? Current => SelectedPage is { } page && views.TryGetValue(page, out var view) ? view : null;

    public void GoBack() => Current?.GoBack();
    public void GoForward() => Current?.GoForward();
    public void Reload() => Current?.Refresh();
    public void GoHome() { if (SelectedPage is { } page) Current?.Navigate(page.Url); }

    /// <summary>
    /// Re-reads where the selected page is. Pages that change address without loading (many wikis
    /// and maps do) raise no navigation event, so the page bar also asks when it's about to be used.
    /// </summary>
    public void RefreshState() { if (SelectedPage is { } page && Current is { } view) Track(page, view); }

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
