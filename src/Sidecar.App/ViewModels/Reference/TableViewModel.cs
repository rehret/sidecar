using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.Core.IO;
using Sidecar.Core.Reference;
using Sidecar.Core.Search;

namespace Sidecar.App.ViewModels.Reference;

/// <summary>An opened table. Narrowing and sorting are only on screen; changes to cells and rows are written right away.</summary>
/// <param name="save">Writes the table, given the bytes it had; false when that didn't work.</param>
/// <param name="dropped">Told what was typed in a cell that's no longer there, because the file changed outside Sidecar.</param>
public sealed partial class TableViewModel(Func<byte[], byte[], bool> save, Action<string> dropped) : ObservableObject
{
    private const double LetterWidth = 7.4, CellPadding = 26, Narrowest = 72, Widest = 400;

    private byte[]? data, replaced;
    private int version;
    private CsvTable table = CsvTable.Parse([]);
    private (int Column, bool Descending)? sort;

    public ObservableCollection<TableColumnViewModel> Columns { get; } = [];
    public ObservableCollection<TableRowViewModel> Rows { get; } = [];
    [ObservableProperty] private string? filter = "";
    [ObservableProperty] private TableRowViewModel? selected;

    public string CountText => Rows.Count == table.Rows.Count ? $"{table.Rows.Count} {(table.Rows.Count == 1 ? "row" : "rows")}" : $"{Rows.Count} of {table.Rows.Count} rows";
    public bool IsEmpty => table.Headings.Count == 0;

    /// <summary>The cell that was typed in but not left yet.</summary>
    public TableCellViewModel? Pending { get; set; }

    /// <summary>A row should come into view; true to start typing in it.</summary>
    public event Action<TableRowViewModel, bool>? RowWanted;

    /// <summary>Shows the file's contents, unless they're what's shown already.</summary>
    public void Load(byte[] bytes)
    {
        if (bytes.SameAs(data) || bytes.SameAs(replaced)) return;
        var read = CsvTable.Parse(bytes);
        if (!read.Headings.SequenceEqual(table.Headings)) sort = null;
        (data, table) = (bytes, read);
        var typed = Pending;
        Pending = null;
        version++;
        Rows.Clear();   // their cells take their width from the columns
        Columns.Clear();
        for (var i = 0; i < table.Headings.Count; i++)
        {
            var longest = table.Rows.Select(r => r[i]).Append(table.Headings[i] + "   ").SelectMany(c => c.Split('\n')).Max(c => c.Length);
            Columns.Add(new TableColumnViewModel(this, i, table.Headings[i], Math.Clamp(longest * LetterWidth + CellPadding, Narrowest, Widest)));
        }
        ShowRows();
        if (typed is { IsChanged: true }) dropped(typed.Typed ?? "");
    }

    partial void OnFilterChanged(string? value) { if (Flush()) ShowRows(); }

    private void ShowRows()
    {
        var words = SearchIndex.WordsIn(Filter ?? "");
        var shown = table.Rows.Select((cells, at) => (cells, at)).Where(r => words.All(w => r.cells.Any(c => SearchIndex.PlaceOf(w, c) >= 0)));
        if (sort is { } by) shown = CellOrder.Sort(shown, r => r.cells[by.Column], by.Descending);
        version++;
        Rows.Clear();
        foreach (var (cells, at) in shown) Rows.Add(new TableRowViewModel(this, version, at, cells));
        for (var i = 0; i < Columns.Count; i++) Columns[i].Mark = sort?.Column != i ? "" : sort.Value.Descending ? "▾" : "▴";
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(IsEmpty));
        AddRowCommand.NotifyCanExecuteChanged();
    }

    public void SortBy(int column)
    {
        if (!Flush()) return;
        sort = sort is { } now && now.Column == column ? now.Descending ? null : (column, true) : (column, false);
        ShowRows();
    }

    /// <summary>Takes over what's still being typed. False when it couldn't be written; it's still there then.</summary>
    public bool Flush() => Pending is not { } cell || cell.Commit();

    /// <summary>The whole table with what's still being typed in it, or null when everything was written.</summary>
    public byte[]? Unsaved => Pending is { IsChanged: true } cell ? table.WithCell(cell.Row, cell.Column, cell.Typed ?? "").ToBytes() : null;

    internal bool Has(TableRowViewModel row) => row.Version == version;

    internal bool Change(TableRowViewModel row, int column, string text)
    {
        var typed = Pending;
        Pending = null;
        if (Write(table.WithCell(row.At, column, text))) return true;
        if (Has(row)) Pending = typed; else dropped(text);
        return false;
    }

    internal void DeleteRow(TableRowViewModel row)
    {
        if (Flush() && Has(row) && Write(table.WithoutRow(row.At))) ShowRows();
    }

    private bool CanAddRow => !IsEmpty;

    [RelayCommand(CanExecute = nameof(CanAddRow))]
    private void AddRow()
    {
        if (!Flush() || !Write(table.WithNewRow())) return;
        ShowRows();
        Show(table.Rows.Count - 1, type: true);
    }

    /// <summary>Brings a row into view, also when the filter hides it.</summary>
    public void Show(int at, bool type = false)
    {
        if (Rows.All(r => r.At != at)) Filter = "";
        if (Rows.FirstOrDefault(r => r.At == at) is not { } row) return;
        Selected = row;
        RowWanted?.Invoke(row, type);
    }

    /// <summary>
    /// Saving reads everything again, this table included. It has to know its own change by then,
    /// or it would draw itself afresh under the cell that's typed in next.
    /// </summary>
    private bool Write(CsvTable changed)
    {
        var (oldData, oldTable, bytes) = (data, table, changed.ToBytes());
        (data, table, replaced) = (bytes, changed, oldData);   // when it can't be written, the old contents are read back
        try { if (save(oldData!, bytes)) return true; }
        finally { replaced = null; }
        if (ReferenceEquals(data, bytes)) (data, table) = (oldData, oldTable);   // else the file was read again, and that's what's shown
        return false;
    }
}
