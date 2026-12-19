using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Sidecar.App.ViewModels;

/// <summary>A row of an opened table.</summary>
public sealed partial class TableRowViewModel : ObservableObject
{
    private readonly TableViewModel table;

    public TableRowViewModel(TableViewModel table, int at, IReadOnlyList<string> cells)
    {
        this.table = table;
        At = at;
        Cells = cells.Select((text, column) => new TableCellViewModel(table, this, column, text)).ToList();
    }

    /// <summary>Its place in the file, whatever the order on screen.</summary>
    public int At { get; }
    public IReadOnlyList<TableCellViewModel> Cells { get; }
    [RelayCommand] private void Delete() => table.DeleteRow(At);
}
