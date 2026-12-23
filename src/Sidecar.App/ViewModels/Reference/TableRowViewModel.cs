using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Sidecar.App.ViewModels.Reference;

/// <summary>A row of an opened table.</summary>
public sealed partial class TableRowViewModel : ObservableObject
{
    private readonly TableViewModel table;

    public TableRowViewModel(TableViewModel table, int version, int at, IReadOnlyList<string> cells)
    {
        this.table = table;
        Version = version;
        At = at;
        Cells = cells.Select((text, column) => new TableCellViewModel(table, this, column, text)).ToList();
    }

    /// <summary>Which drawing of the table it belongs to. Its place means nothing in a later one.</summary>
    public int Version { get; }
    /// <summary>Its place in the file, whatever the order on screen.</summary>
    public int At { get; }
    public IReadOnlyList<TableCellViewModel> Cells { get; }
    [RelayCommand] private void Delete() => table.DeleteRow(this);
}
