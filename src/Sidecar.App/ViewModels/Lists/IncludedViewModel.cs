using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.Core.Lists.Goals;

using Sidecar.Core.Lists;
using Sidecar.Core.Reference;

namespace Sidecar.App.ViewModels.Lists;

/// <summary>
/// Something that a goal or card includes, shown on the bigger one with its own links and needs: a goal, or a card
/// without one.
/// </summary>
public abstract partial class IncludedViewModel(ListsViewModel owner, GoalOrCard bigger) : ObservableObject
{
    protected ListsViewModel Owner => owner;
    protected GoalOrCard Bigger { get; private set; } = bigger;

    /// <summary>What tells rows apart, so a row that stays is updated rather than replaced.</summary>
    public abstract string Key { get; }

    public abstract string Name { get; }
    public abstract string Detail { get; }
    public bool HasDetail => Detail.Length > 0;
    public virtual bool CanStart => false;
    public ObservableCollection<GoalNeedViewModel> Needs { get; } = [];
    public ObservableCollection<LinkChipViewModel> Links { get; } = [];

    /// <summary>This one as the smaller side of including, to take it out with.</summary>
    protected abstract GoalOrCard Choice { get; }

    /// <summary>
    /// What a goal includes directly: the cards its card includes, each as its goal when it has one, then the goals it
    /// names by title.
    /// </summary>
    public static IReadOnlyList<IncludedViewModel> For(ListsViewModel owner, Goal goal)
    {
        var bigger = ListsViewModel.AsChoice(goal);
        var byCard = goal.Card?.Includes.Select(card => Row(owner, bigger, card)) ?? [];
        var byTitle = goal.Includes.Select(included => new IncludedGoalViewModel(owner, bigger, included));
        return byCard.Concat(byTitle).Where(row => row.Key != KeyOf(goal)).DistinctBy(row => row.Key).ToList();
    }

    /// <summary>What a card without a goal includes directly: other cards, each as its goal when it has one.</summary>
    public static IReadOnlyList<IncludedViewModel> For(ListsViewModel owner, ReferenceCard card)
    {
        var bigger = ListsViewModel.AsChoice(card);
        return card.Includes.Select(included => Row(owner, bigger, included)).DistinctBy(row => row.Key).ToList();
    }

    /// <summary>Brings rows in line with what's included now, keeping the rows that stay.</summary>
    public static void Sync(ObservableCollection<IncludedViewModel> rows, IReadOnlyList<IncludedViewModel> now) =>
        Rows.Sync(rows, now, (row, fresh) => row.Key == fresh.Key, fresh => fresh.Refreshed(),
            (row, fresh) => row.TakeFrom(fresh));

    protected static string KeyOf(Goal goal) => $"goal {goal.Id.List}\n{goal.Id.Title}";

    private static IncludedViewModel Row(ListsViewModel owner, GoalOrCard bigger, ReferenceCard card) =>
        card.Goal is { } goal
            ? new IncludedGoalViewModel(owner, bigger, goal)
            : new IncludedCardViewModel(owner, bigger, card);

    /// <summary>Takes what a fresh row for the same thing knows, then shows it.</summary>
    private void TakeFrom(IncludedViewModel fresh)
    {
        Bigger = fresh.Bigger;
        Take(fresh);
        Refresh();
    }

    private IncludedViewModel Refreshed()
    {
        Refresh();
        return this;
    }

    /// <summary>Takes the thing a fresh row of the same kind is for.</summary>
    protected abstract void Take(IncludedViewModel fresh);

    /// <summary>Fills in its needs and links, and says everything changed.</summary>
    protected abstract void Refresh();

    [RelayCommand]
    private void Open() => OpenIt();

    [RelayCommand]
    private void Start() => StartIt();

    [RelayCommand]
    private void CopyName() => owner.CopyName(Name);

    [RelayCommand]
    private void TakeOut() => owner.Exclude(Bigger, Choice);

    protected abstract void OpenIt();

    protected virtual void StartIt()
    {
    }
}