using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Sidecar.App.Controls;

/// <summary>The first rows of a table, small.</summary>
public sealed class TablePreview : Grid
{
    public static readonly StyledProperty<IReadOnlyList<IReadOnlyList<string>>?> RowsProperty = AvaloniaProperty.Register<TablePreview, IReadOnlyList<IReadOnlyList<string>>?>(nameof(Rows));
    public IReadOnlyList<IReadOnlyList<string>>? Rows { get => GetValue(RowsProperty); set => SetValue(RowsProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != RowsProperty) return;
        Children.Clear();
        RowDefinitions.Clear();
        ColumnDefinitions.Clear();
        if (Rows is not { Count: > 0 } rows) return;
        foreach (var _ in rows[0]) ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        for (var r = 0; r < rows.Count; r++)
        {
            RowDefinitions.Add(new RowDefinition(new GridLength(30)));
            for (var c = 0; c < rows[r].Count; c++)
            {
                var text = new TextBlock { Text = rows[r][c].Split('\n')[0], FontSize = 12, Margin = new Thickness(c == 0 ? 16 : 6, 0, 6, 0), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
                var cell = new Border { Child = text, BorderThickness = new Thickness(0, 0, 0, 1) };
                cell[!Border.BorderBrushProperty] = cell.GetResourceObservable("LineBrush").ToBinding();
                SetRow(cell, r);
                SetColumn(cell, c);
                Children.Add(cell);
            }
        }
    }
}
