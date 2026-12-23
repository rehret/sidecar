using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Sidecar.App.ViewModels.Reference;

/// <summary>A heading of an opened table. Picking it sorts by its column, then the other way, then not at all.</summary>
public sealed partial class TableColumnViewModel(TableViewModel table, int index, string title, double width) : ObservableObject
{
    public string Title => title;
    public double Width => width;
    [ObservableProperty] private string mark = "";
    [RelayCommand] private void Sort() => table.SortBy(index);
}
