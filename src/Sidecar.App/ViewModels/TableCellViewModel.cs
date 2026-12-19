using CommunityToolkit.Mvvm.ComponentModel;

namespace Sidecar.App.ViewModels;

/// <summary>A cell that can be typed in. What's typed counts once it's committed: on Enter, or when the cell is left.</summary>
public sealed partial class TableCellViewModel(TableViewModel table, TableRowViewModel row, int column, string text) : ObservableObject
{
    private string saved = text;
    [ObservableProperty] private string? typed = text;

    public double Width => table.Columns[column].Width;
    public string Heading => table.Columns[column].Title;
    private bool IsChanged => (Typed ?? "") != saved;

    partial void OnTypedChanged(string? value) { if (IsChanged) table.Pending = this; }

    public void Commit()
    {
        if (!IsChanged) return;
        var text = Typed ?? "";
        if (table.Change(row.At, column, text)) saved = text; else Typed = saved;
    }

    public void Cancel() => Typed = saved;
}
