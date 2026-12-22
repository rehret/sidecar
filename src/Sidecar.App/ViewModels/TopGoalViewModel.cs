using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.Core.Lists;

namespace Sidecar.App.ViewModels;

/// <summary>The goal opened up on home: its needs to tick off, each with its links.</summary>
public sealed partial class TopGoalViewModel(ListsViewModel owner, GoalListDefinition list, GoalDefinition entry) : ObservableObject
{
    private GoalListDefinition list = list;
    private GoalDefinition entry = entry;

    public GoalId Id => new(list.File, entry.Title);
    public string Title => entry.Title;
    public GoalListDefinition List => list;
    public GoalDefinition Entry => entry;
    public string Detail { get; private set; } = "";
    public double Share { get; private set; }
    public string RingText { get; private set; } = "";
    /// <summary>Nothing left to get, so what's left is doing it.</summary>
    public bool CanFinish { get; private set; }
    public ObservableCollection<TopNeedViewModel> Needs { get; } = [];
    public ObservableCollection<LinkChipViewModel> Links { get; } = [];

    public void Update(GoalListDefinition nowList, GoalDefinition nowEntry, string game)
    {
        (list, entry) = (nowList, nowEntry);
        var needs = owner.Track.Requirements.GetShortfalls(Id);
        Rows.Sync(Needs, needs, (r, n) => r.Need == n.Item, n => new TopNeedViewModel(owner, n), (r, n) => r.Update(n, game));
        Rows.Keep(Links, LinkChipViewModel.For(owner.GoalLinks(entry), game, owner), l => l.Shows);
        var left = needs.Count(n => !n.Met);
        Share = owner.Track.Requirements.GetCompletion(entry) ?? 0;
        RingText = needs.Count == 0 ? "" : $"{needs.Count - left}/{needs.Count}";
        CanFinish = owner.Track.Requirements.CanFinish(entry);
        var first = owner.Track.Requirements.FindBlockingGoals(entry);
        var standing = left == 0 && first.Count > 0 ? "Waiting for " + string.Join(", ", first.Select(owner.NameOf)) : needs.Count == 0 ? entry.Notes.Split('\n')[0].Trim() : left == 0 ? "Has everything" : $"{left} to go";
        Detail = standing;
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand] private void Open() => owner.OpenGoal(list, entry);
    [RelayCommand] private void Finish() => owner.Finish(list, entry.Title);
}
