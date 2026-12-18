using System.ComponentModel;
using Avalonia.Controls;
using Sidecar.App.ViewModels;

namespace Sidecar.App.Views;

/// <summary>A game's home, in the center of the main window.</summary>
public partial class HomeView : UserControl
{
    private const double TwoColumns = 720, Gap = 34, RowGap = 22, OneColumnWidth = 620;
    private HomeViewModel? home;

    public HomeView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => Arrange();
        DataContextChanged += (_, _) =>
        {
            if (home is not null) home.PropertyChanged -= OnHomeChanged;
            home = (DataContext as MainViewModel)?.Home;
            if (home is not null) home.PropertyChanged += OnHomeChanged;
            Arrange();
        };
    }

    private void OnHomeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName)) Arrange();   // a refresh, rather than one property
    }

    private void Arrange()
    {
        if (home is null) return;
        var narrow = Bounds.Width < TwoColumns;   // beside the notes there's room for one column only
        Arrange(Top, GoalsPart, narrow, home.HasLast || home.HasNextCard || home.ShowsLastBox);
        Arrange(Low, LowSide, narrow, home.HasEarlier || home.HasPeople);
    }

    /// <summary>Puts the side part to the right, below when it's narrow, or in the place of a main part that's empty.</summary>
    private static void Arrange(Grid grid, Control side, bool narrow, bool hasMain)
    {
        var right = !narrow && hasMain;
        Grid.SetColumn(side, right ? 1 : 0);
        Grid.SetRow(side, right ? 0 : 1);
        side.MaxWidth = right || narrow ? double.PositiveInfinity : OneColumnWidth;
        side.HorizontalAlignment = right || narrow ? Avalonia.Layout.HorizontalAlignment.Stretch : Avalonia.Layout.HorizontalAlignment.Left;
        side.MinWidth = right || narrow ? 0 : OneColumnWidth;
        grid.ColumnSpacing = right ? Gap : 0;
        grid.RowSpacing = narrow && hasMain ? RowGap : 0;
        grid.ColumnDefinitions[1].Width = right ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
    }
}
