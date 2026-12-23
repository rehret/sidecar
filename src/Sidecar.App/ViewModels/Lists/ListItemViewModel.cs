using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.Core.Lists;

namespace Sidecar.App.ViewModels.Lists;

/// <summary>A list in the sidebar.</summary>
public sealed partial class ListItemViewModel(ListsViewModel owner, GoalList list) : ObservableObject
{
    public GoalList List { get; private set; } = list;
    public string Name => List.Definition.Name;
    public bool HasProblems => List.Definition.Problems.Count > 0;
    [ObservableProperty] private int openCount;
    public string CountText => List.Goals.Count == 0 ? "empty" : List.Goals.All(goal => goal.IsFinished) ? "all done" : $"{OpenCount} working on";
    [ObservableProperty] private bool isOpen;

    public void Update(GoalList list, int open)
    {
        List = list;
        OpenCount = open;
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(HasProblems));
    }

    [RelayCommand] private void Open() => owner.ShowList(List.Definition.File);
}
