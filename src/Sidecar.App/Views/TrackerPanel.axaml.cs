using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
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

    /// <summary>Opens the link of what the need is for. With several, it asks which.</summary>
    private void OnNeedGoal(object? sender, RoutedEventArgs e)
    {
        if (RowOf<NeedRowViewModel>(sender) is not { } row || DataContext is not ListsViewModel lists) return;
        var at = (Control)sender!;
        if (row.Goals is [var only]) Open(only);
        else Menus.Show(at, row.Goals.Select(g =>
        {
            var links = lists.GoalLinks(g.Entry);
            if (links.Count < 2) return Menus.Item(row.NameOf(g), () => Open(g));
            var menu = Menus.Submenu(row.NameOf(g));
            foreach (var link in links) menu.Items.Add(Menus.Item(link.Label, () => lists.Open(link)));
            return menu;
        }));

        void Open((Core.Lists.GameList List, Core.Lists.ListEntry Entry) goal)
        {
            if (lists.GoalLinks(goal.Entry) is { Count: > 0 } links) OpenOneOf(at, links, lists.Open);
            else lists.OpenGoal(goal.List, goal.Entry);
        }
    }

    /// <summary>Opens the entry's link, or lets the user pick one, or shows its list when it has none.</summary>
    private void OnEntryTitle(object? sender, RoutedEventArgs e)
    {
        if (RowOf<OpenEntryViewModel>(sender) is not { } row) return;
        if (row.Links is { Count: > 0 } links) OpenOneOf((Control)sender!, links, row.Open);
        else row.Show();
    }

    private static void OpenOneOf(Control at, IReadOnlyList<Core.Lists.ListLink> links, Action<Core.Lists.ListLink> open)
    {
        if (links.Count == 1) open(links[0]);
        else Menus.Show(at, links.Select(l => Menus.Item(l.Label, () => open(l))));
    }

    private void OnGoalMenu(object? sender, ContextRequestedEventArgs e)
    {
        if (DataContext is ListsViewModel lists && RowOf<OpenEntryViewModel>(sender) is { } row) Menus.Show((Control)sender!, e, RowMenus.ForGoal(lists, row.List, row.Entry));
    }

    private void OnNeedMenu(object? sender, ContextRequestedEventArgs e)
    {
        if (DataContext is ListsViewModel lists && RowOf<NeedRowViewModel>(sender) is { } row) Menus.Show((Control)sender!, e, RowMenus.ForNeed(lists, row.Open));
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
        else if (e.Key == Key.Enter)
        {
            TakeCount(sender);
            // A new count can move the row, which drops the focus; give it back so typing can go on.
            Dispatcher.UIThread.Post(() =>
            {
                if (this.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(b => b.Classes.Contains("count") && b.DataContext == row) is not { } again) return;
                again.Focus();
                again.SelectAll();
            }, DispatcherPriority.Background);
        }
        else return;
        box.SelectAll();
        e.Handled = true;
    }

    private bool taking;

    private void TakeCount(object? sender)
    {
        // Moving the row takes the focus off its box, which ends up here again.
        if (taking || sender is not TextBox box || RowOf<NeedRowViewModel>(sender) is not { } row) return;
        taking = true;
        try { row.SetCount(box.Text); }
        finally { taking = false; }
        box.SetCurrentValue(TextBox.TextProperty, row.CountText);   // what wasn't a number goes back to what it was
    }
}
