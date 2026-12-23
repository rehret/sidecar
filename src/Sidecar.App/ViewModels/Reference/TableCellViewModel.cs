using CommunityToolkit.Mvvm.ComponentModel;

namespace Sidecar.App.ViewModels.Reference;

/// <summary>A cell that can be typed in. What's typed counts once it's committed: on Enter, or when the cell is left.</summary>
public sealed partial class TableCellViewModel(TableViewModel table, TableRowViewModel row, int column, string text) : ObservableObject
{
    private string saved = text;
    [ObservableProperty] private string? typed = text;

    public double Width => table.Columns[column].Width;
    public string Heading => table.Columns[column].Title;
    public int Row => row.At;
    public int Column => column;
    public bool IsChanged => (Typed ?? "") != saved;

    partial void OnTypedChanged(string? value) { if (IsChanged) table.Pending = this; }

    /// <summary>False when it couldn't be written. Then what was typed stays, to try again.</summary>
    public bool Commit()
    {
        if (!IsChanged || !table.Has(row)) return true;   // a row that was taken off the screen still loses the focus
        var text = Typed ?? "";
        if (table.Change(row, column, text)) saved = text;
        else if (table.Has(row)) return false;
        return true;
    }

    public void Cancel() => Typed = saved;
}
