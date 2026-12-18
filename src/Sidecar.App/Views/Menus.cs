using Avalonia.Automation;
using Avalonia.Controls;

namespace Sidecar.App.Views;

/// <summary>Menus whose items depend on what's in the lists, so they're built when they open.</summary>
internal static class Menus
{
    /// <summary>A menu item. Titles are shown as they are: "_" would otherwise mark a shortcut key.</summary>
    public static MenuItem Item(string text, Action click)
    {
        var item = Submenu(text);
        item.Click += (_, _) => click();
        return item;
    }

    public static MenuItem Submenu(string text)
    {
        var item = new MenuItem { Header = new TextBlock { Text = text } };
        AutomationProperties.SetName(item, text);
        return item;
    }

    public static void Show(Control at, IEnumerable<Control> items)
    {
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        foreach (var item in items) menu.Items.Add(item);
        menu.ShowAt(at);
    }
}
