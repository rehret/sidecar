using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Sidecar.App.ViewModels.Reference;

/// <summary>Cards under one heading. A long section shows its first ones until it's opened up, and can be closed again.</summary>
public sealed partial class ReferenceSectionViewModel(string? title, Action openOrClose) : ObservableObject
{
    private const int Most = 6;

    /// <summary>Null when there are no headings.</summary>
    public string? Title => title;
    public int Count { get; private set; }
    public ObservableCollection<ReferenceCardViewModel> Cards { get; } = [];
    public string? ShowAllText { get; private set; }

    /// <param name="isOpenedUp">Opened up by the player, rather than shown whole for another reason.</param>
    public void Update(IReadOnlyList<ReferenceCardViewModel> cards, bool whole, bool isOpenedUp)
    {
        Count = cards.Count;
        Rows.Sync(Cards, whole || isOpenedUp ? cards : cards.Take(Most).ToList(), ReferenceEquals, c => c, (_, _) => { });
        ShowAllText = Cards.Count < Count ? $"Show all {Count}" : isOpenedUp && !whole && Count > Most ? "Show fewer" : null;
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand] private void ShowAll() => openOrClose();
}
