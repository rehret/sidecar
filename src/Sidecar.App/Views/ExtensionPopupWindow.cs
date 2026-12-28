using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Sidecar.App.Controls;
using Sidecar.App.Services;

namespace Sidecar.App.Views;

/// <summary>
/// An extension's popup in a small window below the extensions button, sized to its page as a browser sizes it,
/// and closed when another window is clicked.
/// </summary>
public sealed class ExtensionPopupWindow : Window
{
    // A browser's limits for a popup's size.
    private const double SmallestWidth = 200;
    private const double SmallestHeight = 100;
    private const double LargestWidth = 800;
    private const double LargestHeight = 600;

    /// <summary>The width a page that fills any width gets, such as Bitwarden's, which sizes itself only in a real browser popup.</summary>
    private const double FlowingWidth = 380;

    private readonly NativeWebView view;
    private PixelPoint corner;   // the anchor's bottom right, which the window's top right stays at

    /// <param name="openElsewhere">Where a page the popup opens goes, such as a sign-in page or the extension's options.</param>
    public ExtensionPopupWindow(ExtensionPage popup, Action<Uri> openElsewhere)
    {
        Title = popup.Name;
        WindowDecorations = Avalonia.Controls.WindowDecorations.BorderOnly;
        ShowInTaskbar = false;
        CanResize = false;
        // It starts as small as a popup can be, as a browser's does, since a page measures no smaller than its window.
        // It stays unseen until it has grown to its page.
        Width = SmallestWidth;
        Height = SmallestHeight;
        Opacity = 0;
        view = PageHost.CreateView(popup.Address, address =>
        {
            openElsewhere(address);
            Close();
        });
        // Popups often draw themselves after loading, so the size is taken again a little later.
        view.NavigationCompleted += async (_, _) =>
        {
            foreach (var wait in new[] { 0, 400, 1200 })
            {
                await Task.Delay(wait);
                await FitToPageAsync();
                Opacity = 1;
            }
        };
        Content = view;
        Deactivated += (_, _) => Close();
    }

    /// <summary>Shows it with its top right at the anchor's bottom right.</summary>
    public void ShowBelow(Control anchor, Window owner)
    {
        corner = anchor.PointToScreen(new Point(anchor.Bounds.Width, anchor.Bounds.Height));
        Place();
        Show(owner);
    }

    private async Task FitToPageAsync()
    {
        if (!IsVisible || await MeasurePageAsync() is not [var width, var height]) return;
        // A page as narrow as the window has no width of its own: it gets the usual one, and is measured again there.
        var flows = width <= Width && Width == SmallestWidth;
        if (flows)
        {
            Width = FlowingWidth;
            await Task.Delay(50);
            if (await MeasurePageAsync() is not [_, var heightThere]) return;
            height = heightThere;
        }
        Width = Math.Clamp(Math.Max(width, Width), SmallestWidth, LargestWidth);
        Height = Math.Clamp(height, SmallestHeight, LargestHeight);
        Place();
    }

    /// <summary>The page's width and height, which are never less than the window's; null when it can't be asked.</summary>
    private async Task<double[]?> MeasurePageAsync()
    {
        try
        {
            var measured = await view.InvokeScript("[document.documentElement.scrollWidth, document.documentElement.scrollHeight]");
            return measured is null ? null : JsonSerializer.Deserialize<double[]>(measured);
        }
        catch (Exception) { return null; }   // closed, or the page went away
    }

    private void Place() => Position = new PixelPoint(corner.X - (int)(Width * DesktopScaling), corner.Y);
}
