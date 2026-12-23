using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.App.ViewModels.Lists;
using Sidecar.Core.Lists.Goals;

namespace Sidecar.App.ViewModels.Home;

/// <summary>The goal opened up on home: its needs to tick off, each with its links.</summary>
public sealed partial class TopGoalViewModel(ListsViewModel owner, Goal goal) : ObservableObject
{
    public Goal Goal { get; private set; } = goal;
    public GoalId Id => Goal.Id;
    public string Title => Goal.Definition.Title;
    public string Detail { get; private set; } = "";
    public double Share { get; private set; }
    public string RingText { get; private set; } = "";
    /// <summary>Nothing left to get, so what's left is doing it.</summary>
    public bool CanFinish { get; private set; }
    public ObservableCollection<TopNeedViewModel> Needs { get; } = [];
    public ObservableCollection<LinkChipViewModel> Links { get; } = [];

    public void Update(Goal value, string game)
    {
        Goal = value;
        var needs = Goal.GetShortfalls();
        Rows.Sync(Needs, needs, (r, n) => r.Need == n.Item, n => new TopNeedViewModel(owner, n), (r, n) => r.Update(n, game));
        Rows.Keep(Links, LinkChipViewModel.For(owner.GoalLinks(Goal.Definition), game, owner), l => l.Shows);
        var left = needs.Count(n => !n.Met);
        Share = Goal.GetCompletion() ?? 0;
        RingText = needs.Count == 0 ? "" : $"{needs.Count - left}/{needs.Count}";
        CanFinish = Goal.CanFinish();
        var first = Goal.FindBlockingGoals();
        var standing = left == 0 && first.Count > 0 ? "Waiting for " + string.Join(", ", first.Select(g => g.Definition.Title)) : needs.Count == 0 ? Goal.Definition.Notes.Split('\n')[0].Trim() : left == 0 ? "Has everything" : $"{left} to go";
        Detail = standing;
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand] private void Open() => owner.OpenGoal(Goal);
    [RelayCommand] private void Finish() => owner.Finish(Goal.List.Definition, Title);
}
