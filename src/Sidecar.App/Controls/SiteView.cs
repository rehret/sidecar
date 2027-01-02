using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Sidecar.Core.Config;

namespace Sidecar.App.Controls;

/// <summary>
/// A website shown in place, on Sidecar's shared browser profile, as a page in the sidebar is. The web view is made
/// when it's first shown and kept, so the site keeps its place while hidden or moved.
/// </summary>
public sealed class SiteView : Panel
{
    public static readonly StyledProperty<string?> AddressProperty = AvaloniaProperty.Register<SiteView, string?>(nameof(Address));

    /// <summary>
    /// Windows draws a web view over everything else in the window, so while a pane is dragged it's hidden
    /// and the site's name shows in its place, under the shading of where the pane would land.
    /// </summary>
    public static readonly StyledProperty<bool> IsCoveredProperty = AvaloniaProperty.Register<SiteView, bool>(nameof(IsCovered));

    private readonly TextBlock stand = new() { Classes = { "hint" }, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
    private NativeWebView? view;
    private string? loaded;   // the card's address the view was last sent to

    public SiteView() => Children.Add(stand);

    public string? Address { get => GetValue(AddressProperty); set => SetValue(AddressProperty, value); }
    public bool IsCovered { get => GetValue(IsCoveredProperty); set => SetValue(IsCoveredProperty, value); }

    /// <summary>The web view, once made.</summary>
    internal NativeWebView? WebView => view;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty || change.Property == AddressProperty) ShowSite();
        else if (change.Property == IsCoveredProperty) Cover();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ShowSite();
    }

    /// <summary>Loads the card's address when first shown, and again only when the card's address is edited, not when the site moves on from it.</summary>
    private void ShowSite()
    {
        if (!IsVisible || VisualRoot is null || Address is not { } address || !GameLibrary.IsWebUrl(address)) return;
        if (view is null)
        {
            view = PageHost.CreateView(new Uri(address));
            Children.Add(view);
            Cover();
        }
        else if (address != loaded) view.Navigate(new Uri(address));
        loaded = address;
    }

    private void Cover()
    {
        stand.Text = Address;
        stand.IsVisible = IsCovered;
        if (view is not null) view.IsVisible = !IsCovered;
    }
}
