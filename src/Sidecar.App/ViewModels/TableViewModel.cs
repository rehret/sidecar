using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.Core.IO;
using Sidecar.Core.Reference;
using Sidecar.Core.Search;

namespace Sidecar.App.ViewModels;

/// <summary>An opened table. Narrowing and sorting are only on screen; changes to cells and rows are written right away.</summary>
/// <param name="save">Writes the table, given the bytes it had; false when that didn't work.</param>
public sealed partial class TableViewModel(Func<byte[], byte[], bool> save) : ObservableObject
{
    private const double LetterWidth = 7.4, CellPadding = 26, Narrowest = 72, Widest = 400;

    private byte[]? data;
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
        if (bytes.SameAs(data)) return;
        var read = CsvTable.Parse(bytes);
        if (!read.Headings.SequenceEqual(table.Headings)) sort = null;
        (data, table) = (bytes, read);
        Pending = null;
        Rows.Clear();   // their cells take their width from the columns
        Columns.Clear();
        for (var i = 0; i < table.Headings.Count; i++)
        {
            var longest = table.Rows.Select(r => r[i]).Append(table.Headings[i] + "   ").SelectMany(c => c.Split('\n')).Max(c => c.Length);
            Columns.Add(new TableColumnViewModel(this, i, table.Headings[i], Math.Clamp(longest * LetterWidth + CellPadding, Narrowest, Widest)));
        }
        ShowRows();
    }

    partial void OnFilterChanged(string? value)
    {
        Flush();
        ShowRows();
    }

    private void ShowRows()
    {
        var words = SearchIndex.WordsIn(Filter ?? "");
        var shown = table.Rows.Select((cells, at) => (cells, at)).Where(r => words.All(w => r.cells.Any(c => SearchIndex.PlaceOf(w, c) >= 0)));
        if (sort is { } by) shown = CellOrder.Sort(shown, r => r.cells[by.Column], by.Descending);
        Rows.Clear();
        foreach (var (cells, at) in shown) Rows.Add(new TableRowViewModel(this, at, cells));
        for (var i = 0; i < Columns.Count; i++) Columns[i].Mark = sort?.Column != i ? "" : sort.Value.Descending ? "▾" : "▴";
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(IsEmpty));
    }

    public void SortBy(int column)
    {
        Flush();
        sort = sort is { } now && now.Column == column ? now.Descending ? null : (column, true) : (column, false);
        ShowRows();
    }

    /// <summary>Takes over what's still being typed.</summary>
    public void Flush()
    {
        var cell = Pending;
        Pending = null;
        cell?.Commit();
    }

    internal bool Change(int row, int column, string text) => Write(table.WithCell(row, column, text));

    internal void DeleteRow(int row)
    {
        Flush();
        if (Write(table.WithoutRow(row))) ShowRows();
    }

    [RelayCommand]
    private void AddRow()
    {
        Flush();
        if (!Write(table.WithNewRow())) return;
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
        (data, table) = (bytes, changed);
        if (save(oldData!, bytes)) return true;
        if (ReferenceEquals(data, bytes)) (data, table) = (oldData, oldTable);   // else the file was read again, and that's what's shown
        return false;
    }
}
