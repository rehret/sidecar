using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.Core.Lists.Goals;

namespace Sidecar.App.ViewModels.Lists;

/// <summary>An unfinished entry in the panel: one that has everything, or one without needs.</summary>
public sealed partial class OpenGoalViewModel(ListsViewModel owner, Goal goal) : ObservableObject
{
    public Goal Goal { get; private set; } = goal;
    public string Title => Goal.Definition.Title;
    public bool Ready => Goal.IsReady();
    /// <summary>Where its title leads.</summary>
    public IReadOnlyList<ListLink> Links => owner.GoalLinks(Goal.Definition);
    public string Detail => string.Join(" · ", new[] { Ready ? "Has everything" : null, Goal.Definition.Notes.Split('\n')[0].Trim() }.Where(s => !string.IsNullOrEmpty(s)));
    public bool HasDetail => Detail.Length > 0;

    public void Update(Goal value)
    {
        Goal = value;
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand] private void Finish() => owner.Finish(Goal.List.Definition, Title);

    public void Open(ListLink link) => owner.Open(link);
    public void Show() => owner.OpenGoal(Goal);
}
