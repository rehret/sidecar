using Avalonia.Controls;
using Avalonia.Interactivity;
using Sidecar.App.ViewModels;

namespace Sidecar.App.Views;

/// <summary>A whole list, in the center of the main window.</summary>
public partial class ListScreen : UserControl
{
    public ListScreen() => InitializeComponent();

    private void OnStage(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: EntryRowViewModel row } button) Menus.Show(button, row.Stages.Select(s => Menus.Item(s, () => row.SetStage(s))));
    }

    private void OnBelongsTo(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { DataContext: LeftoverViewModel row } button) return;
        var items = row.Candidates().Select(c => Menus.Item(c, () => row.GiveTo(c))).ToList();
        Menus.Show(button, items.Count > 0 ? items : [new MenuItem { Header = "Nothing it could belong to", IsEnabled = false }]);
    }
}
