using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.Core.Lists;

namespace Sidecar.App.ViewModels;

/// <summary>A list in the sidebar.</summary>
public sealed partial class ListItemViewModel(ListsViewModel owner, GameList list) : ObservableObject
{
    public GameList List { get; private set; } = list;
    public string Name => List.Name;
    public bool HasProblems => List.Problems.Count > 0;
    [ObservableProperty] private int openCount;
    public string CountText => List.Entries.Count == 0 ? "empty" : List.Entries.All(e => owner.Track.IsFinished(List, e)) ? "all done" : owner.Track.HasSections(List) ? $"{OpenCount} working on" : $"{OpenCount} open";
    [ObservableProperty] private bool isOpen;

    public void Update(GameList list, int open)
    {
        List = list;
        OpenCount = open;
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(HasProblems));
    }

    [RelayCommand] private void Open() => owner.ShowList(List.File);
}
