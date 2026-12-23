using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Sidecar.App.Services;
using Sidecar.App.ViewModels.Settings;

namespace Sidecar.App.Views.Settings;

public partial class SitesView : UserControl
{
    public SitesView()
    {
        InitializeComponent();
        Help.Text = $"Sites where you look things up, such as a wiki or a trading site. Every goal and need gets a link to each of these, found by its name, so one click takes you to its page. Drag them into the order you want the links in. You can also add one from the site itself: open it in Sidecar, right-click its search box and pick \"{SearchBox.MenuText}\".";
        // On the way down: the list itself takes Enter and the arrows before they'd bubble back up.
        SiteList.AddHandler(KeyDownEvent, OnRowKey, RoutingStrategies.Tunnel);
    }

    private static bool OnButton(RoutedEventArgs e) => (e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not null;

    private void OnDoubleTapped(object? sender, TappedEventArgs e) { if (!OnButton(e)) (DataContext as SitesViewModel)?.EditCommand.Execute(null); }

    private async void OnRowKey(object? sender, KeyEventArgs e)
    {
        if (DataContext is not SitesViewModel { Selected: not null } sites || OnButton(e)) return;
        Func<Task>? act = (e.Key, e.KeyModifiers) switch
        {
            (Key.Enter or Key.F2, KeyModifiers.None) => () => sites.EditCommand.ExecuteAsync(null),
            (Key.Delete, KeyModifiers.None) => () => sites.RemoveCommand.ExecuteAsync(null),
            (Key.Up, KeyModifiers.Alt) => () => { sites.Move(-1); return Task.CompletedTask; },
            (Key.Down, KeyModifiers.Alt) => () => { sites.Move(1); return Task.CompletedTask; },
            _ => null,
        };
        if (act is null) return;
        e.Handled = true;
        await act();
        // The rows were rebuilt; put the focus back on the selected one once it's drawn.
        Dispatcher.UIThread.Post(() => (SiteList.ContainerFromIndex(SiteList.SelectedIndex) ?? SiteList).Focus(), DispatcherPriority.Background);
    }
}
