using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Sidecar.App.ViewModels;

/// <summary>Cards under one heading. A long section shows its first ones until it's opened up.</summary>
public sealed partial class ReferenceSectionViewModel(string? title, Action showAll) : ObservableObject
{
    private const int Most = 6;

    /// <summary>Null when there are no headings.</summary>
    public string? Title => title;
    public int Count { get; private set; }
    public ObservableCollection<ReferenceCardViewModel> Cards { get; } = [];
    public string? ShowAllText { get; private set; }

    public void Update(IReadOnlyList<ReferenceCardViewModel> cards, bool whole)
    {
        Count = cards.Count;
        Rows.Sync(Cards, whole ? cards : cards.Take(Most).ToList(), ReferenceEquals, c => c, (_, _) => { });
        ShowAllText = Cards.Count < Count ? $"Show all {Count}" : null;
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand] private void ShowAll() => showAll();
}
