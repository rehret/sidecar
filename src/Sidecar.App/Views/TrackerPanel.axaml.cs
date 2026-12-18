using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Sidecar.App.ViewModels;

namespace Sidecar.App.Views;

/// <summary>What's still needed, above the notes. Its header is part of the window's title bar.</summary>
public partial class TrackerPanel : UserControl
{
    public TrackerPanel() => InitializeComponent();

    /// <summary>Space to leave at the right end of the header, where the window's own buttons are.</summary>
    public double HeaderRoom { set => Header.Padding = new Thickness(6, 0, value, 0); }

    private static T? RowOf<T>(object? sender) where T : class => (sender as Control)?.DataContext as T;

    private void OnNeedName(object? sender, RoutedEventArgs e)
    {
        if (RowOf<NeedRowViewModel>(sender) is { } row && DataContext is ListsViewModel lists) OpenOneOf((Control)sender!, row.Links, lists.Open);
    }

    /// <summary>Opens the entry's link, or lets the user pick one, or shows its list when it has none.</summary>
    private void OnEntryTitle(object? sender, RoutedEventArgs e)
    {
        if (RowOf<OpenEntryViewModel>(sender) is not { } row) return;
        if (row.Entry.Links.Count == 0) row.ShowList();
        else OpenOneOf((Control)sender!, row.Entry.Links, row.Open);
    }

    private static void OpenOneOf(Control at, IReadOnlyList<Core.Lists.ListLink> links, Action<Core.Lists.ListLink> open)
    {
        if (links.Count == 1) open(links[0]);
        else Menus.Show(at, links.Select(l => Menus.Item(l.Label, () => open(l))));
    }

    private void OnStages(object? sender, RoutedEventArgs e)
    {
        if (RowOf<OpenEntryViewModel>(sender) is { } row) Menus.Show((Control)sender!, row.List.Stages.Select(s => Menus.Item(s, () => row.SetStage(s))));
    }

    // ---- the typed count: taken on Enter or when the box is left ----

    private void OnCountEntered(object? sender, RoutedEventArgs e) => Dispatcher.UIThread.Post(() => (sender as TextBox)?.SelectAll());

    private void OnCountLeft(object? sender, RoutedEventArgs e) => TakeCount(sender);

    private void OnCountKey(object? sender, KeyEventArgs e)
    {
        if (sender is not TextBox box || RowOf<NeedRowViewModel>(sender) is not { } row) return;
        if (e.Key == Key.Escape) box.SetCurrentValue(TextBox.TextProperty, row.CountText);
        else if (e.Key == Key.Enter) TakeCount(sender);
        else return;
        box.SelectAll();
        e.Handled = true;
    }

    private static void TakeCount(object? sender)
    {
        if (sender is not TextBox box || RowOf<NeedRowViewModel>(sender) is not { } row) return;
        row.SetCount(box.Text);
        box.SetCurrentValue(TextBox.TextProperty, row.CountText);   // what wasn't a number goes back to what it was
    }
}
