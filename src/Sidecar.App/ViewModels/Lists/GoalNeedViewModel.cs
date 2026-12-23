using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.App.Controls;
using Sidecar.Core.Lists;
using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Lists.Needs;

namespace Sidecar.App.ViewModels.Lists;

/// <summary>A need on a list's own screen.</summary>
public sealed partial class GoalNeedViewModel(ListScreenViewModel screen, Goal goal, Requirement need) : ObservableObject
{
    private ListScreenViewModel screen = screen;
    private Goal goal = goal;
    private Requirement need = need;
    private GoalDefinition entry => goal.Definition;
    private GoalListDefinition list => goal.List.Definition;
    private string title => entry.Title;
    private Playthrough Playthrough => goal.List.Playthrough;
    private ItemKey Ref => entry.GetItemKey(need);
    private ListsViewModel Owner => screen.Owner;
    private bool UsedUp => Playthrough.IsConsumed(need);
    public string Name => need.Name;
    public string Detail => string.Join(" · ", new[] { ShowsCount ? null : need.Amount?.ToString(), UsedUp ? "gets used up" : null, need.GoalSpecific ? "only this goal" : null }.Where(s => s is not null));
    public ObservableCollection<LinkRowViewModel> Links { get; } = [];

    // ---- having it ----

    public bool IsNice => need.Optional;
    private bool IsFinished => goal.IsFinished;
    public bool IsMet => goal.Requirements.FirstOrDefault(n => n.Item == Ref) is { } own && goal.IsMet(own);
    /// <summary>What a finished goal required was there when it was finished.</summary>
    public bool CanTick => !IsFinished || need.Optional;
    public bool ShowsCount => need.Count > 1 && !IsFinished;
    public string CountText => $"{Playthrough.GetAmountHeld(Ref)} of {need.Count}";
    public bool CanAddOne => ShowsCount && !IsMet;

    /// <summary>Where its name leads, besides its own links.</summary>
    public ObservableCollection<LinkChipViewModel> Found { get; } = [];

    [RelayCommand]
    private void Toggle()
    {
        if (IsFinished && need.Optional && UsedUp)
        {
            if (IsMet) Owner.Do(() => Owner.ProgressEditor.Unspend(list, title, Name));
            else if (goal.FindRemainingOptional(Ref) is { } open) Owner.Tick(open);
        }
        else if (CanTick) Owner.SetHave(Ref, IsMet ? 0 : need.Count);
        OnPropertyChanged(nameof(IsMet));   // the tick shows what's so, also when it didn't take
    }

    [RelayCommand] private void AddOne() => Owner.SetHave(Ref, Playthrough.GetAmountHeld(Ref) + 1);

    [RelayCommand]
    private async Task MoveToGoal()
    {
        if (screen.Questions is not { } questions) return;
        var others = Names.InOrder(list.Goals.Select(e => e.Title).Where(t => !Names.Same(t, title)), t => t);
        if (others.Count == 0) await questions.Inform("Move to another goal", "This list has no other goal.");
        else if (await questions.Pick("Move to another goal", $"Which goal needs \"{Name}\"?", others) is { } at) Owner.Do(() => Owner.ListEditor.MoveNeedTo(list, title, Name, others[at]));
    }

    public void Update(ListScreenViewModel nowScreen, Goal nowGoal, Requirement value)
    {
        (screen, goal) = (nowScreen, nowGoal);
        need = value;
        Rows.Keep(Found, LinkChipViewModel.For(Owner.LinksOf(Ref, need.Links).Except(need.Links), "", Owner), l => l.Shows);
        LinkRowViewModel.Sync(Links, screen, title, Name, need.Links);
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand]
    private async Task Edit()
    {
        var now = new RequirementChange(Name, need.Amount, UsedUp, need.GoalSpecific, need.Optional);
        if (screen.Questions is not { } questions || screen.GoalDialogs is not { } goalDialogs) return;
        if (await goalDialogs.EditNeed(now) is not { } to || to == now) return;
        var (inList, goalTitle, everywhere) = (list, title, true);
        if (!now.GoalSpecific && !to.GoalSpecific && !Names.Same(to.Name, now.Name) && Owner.Everywhere.Goals.Select(g => g.Definition).Count(e => e.Needs.Any(n => !n.GoalSpecific && Names.Same(n.Name, now.Name))) is var users and > 1)
        {
            var where = await questions.Choose("Rename need", $"{users} entries need \"{now.Name}\".", $"Rename in all {users}", "Only here");
            if (where < 0) return;
            everywhere = where == 0;
        }
        Owner.Do(() => Owner.ListEditor.ChangeNeed(inList, goalTitle, now, to, everywhere));
    }

    [RelayCommand]
    private async Task AddLink()
    {
        if (screen.GoalDialogs is not null && await screen.GoalDialogs.EditLink(Name) is { } link) Owner.Do(() => Owner.ListEditor.AddLink(list, title, Name, link));
    }

    /// <summary>Moves it among the needs it's shown with: the required ones, or the nice to have.</summary>
    public void Move(int by)
    {
        var shown = entry.Needs.Where(n => n.Optional == need.Optional).ToList();
        var to = shown.IndexOf(need) + by;
        if (to >= 0 && to < shown.Count) Owner.Do(() => Owner.ListEditor.MoveNeed(list, title, Name, entry.Needs.ToList().IndexOf(shown[to]) - entry.Needs.ToList().IndexOf(need)));
    }

    [RelayCommand] private void MoveUp() => Move(-1);
    [RelayCommand] private void MoveDown() => Move(1);
    [RelayCommand] private void ReorderLinks(Reorder move) => LinkRowViewModel.Drop(move);

    [RelayCommand] private void CopyName() => Owner.CopyName(Name);
    [RelayCommand] private void Remove() => Owner.Do(() => Owner.ListEditor.RemoveNeed(list, title, Name));
}
