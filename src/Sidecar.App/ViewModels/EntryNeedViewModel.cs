using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.App.Controls;
using Sidecar.Core.Lists;

namespace Sidecar.App.ViewModels;

/// <summary>A need on a list's own screen.</summary>
public sealed partial class EntryNeedViewModel(ListScreenViewModel screen, GoalDefinition entry, Requirement need) : ObservableObject
{
    private ListScreenViewModel screen = screen;
    private GoalDefinition entry = entry;
    private Requirement need = need;
    private string title => entry.Title;
    private Tracker Track => Owner.Track;
    private ItemKey Ref => entry.GetItemKey(need);
    private ListsViewModel Owner => screen.Owner;
    private bool UsedUp => Track.Requirements.IsConsumed(need);
    public string Name => need.Name;
    public string Detail => string.Join(" · ", new[] { ShowsCount ? null : need.Amount?.ToString(), UsedUp ? "gets used up" : null, need.GoalSpecific ? "only this goal" : null }.Where(s => s is not null));
    public ObservableCollection<LinkRowViewModel> Links { get; } = [];

    // ---- having it ----

    public bool IsNice => need.Optional;
    private bool IsFinished => Track.Status.IsFinished(screen.List, entry);
    public bool IsMet => Track.Requirements.GetGoalRequirements(entry).FirstOrDefault(n => n.Item == Ref) is { } own && Track.Requirements.IsMet(screen.List, entry, own);
    /// <summary>What a finished goal required was there when it was finished.</summary>
    public bool CanTick => !IsFinished || need.Optional;
    public bool ShowsCount => need.Count > 1 && !IsFinished;
    public string CountText => $"{Track.Requirements.GetAmountHeld(Ref)} of {need.Count}";
    public bool CanAddOne => ShowsCount && !IsMet;

    /// <summary>Where its name leads, besides its own links.</summary>
    public ObservableCollection<LinkChipViewModel> Found { get; } = [];

    [RelayCommand]
    private void Toggle()
    {
        if (IsFinished && need.Optional && UsedUp)
        {
            if (IsMet) Owner.Do(e => e.Unspend(screen.List, title, Name));
            else if (Track.Requirements.FindRemainingOptional(screen.List, entry, Ref) is { } open) Owner.Tick(open);
        }
        else if (CanTick) Owner.SetHave(Ref, IsMet ? 0 : need.Count);
        OnPropertyChanged(nameof(IsMet));   // the tick shows what's so, also when it didn't take
    }

    [RelayCommand] private void AddOne() => Owner.SetHave(Ref, Track.Requirements.GetAmountHeld(Ref) + 1);

    [RelayCommand]
    private async Task MoveToGoal()
    {
        if (screen.Dialogs is not { } dialogs) return;
        var others = Names.InOrder(screen.List.Entries.Select(e => e.Title).Where(t => !Names.Same(t, title)), t => t);
        if (others.Count == 0) await dialogs.Inform("Move to another goal", "This list has no other goal.");
        else if (await dialogs.Pick("Move to another goal", $"Which goal needs \"{Name}\"?", others) is { } at) Owner.Do(e => e.MoveNeedTo(screen.List, title, Name, others[at]));
    }

    public void Update(ListScreenViewModel nowScreen, GoalDefinition nowEntry, Requirement value)
    {
        (screen, entry) = (nowScreen, nowEntry);
        need = value;
        Rows.Keep(Found, LinkChipViewModel.For(Owner.LinksOf(Ref, need.Links).Except(need.Links), "", Owner), l => l.Shows);
        LinkRowViewModel.Sync(Links, screen, title, Name, need.Links);
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand]
    private async Task Edit()
    {
        var now = new RequirementChange(Name, need.Amount, UsedUp, need.GoalSpecific, need.Optional);
        if (screen.Dialogs is not { } dialogs || await dialogs.EditNeed(now) is not { } to || to == now) return;
        var (list, goal, everywhere) = (screen.List, title, true);
        if (!now.GoalSpecific && !to.GoalSpecific && !Names.Same(to.Name, now.Name) && Owner.Everywhere.Lists.SelectMany(l => l.Entries).Count(e => e.Needs.Any(n => !n.GoalSpecific && Names.Same(n.Name, now.Name))) is var users and > 1)
        {
            var where = await dialogs.Choose("Rename need", $"{users} entries need \"{now.Name}\".", $"Rename in all {users}", "Only here");
            if (where < 0) return;
            everywhere = where == 0;
        }
        Owner.Do(e => e.ChangeNeed(list, goal, now, to, everywhere));
    }

    [RelayCommand]
    private async Task AddLink()
    {
        if (screen.Dialogs is not null && await screen.Dialogs.EditLink(Name) is { } link) Owner.Do(e => e.AddLink(screen.List, title, Name, link));
    }

    /// <summary>Moves it among the needs it's shown with: the required ones, or the nice to have.</summary>
    public void Move(int by)
    {
        var shown = entry.Needs.Where(n => n.Optional == need.Optional).ToList();
        var to = shown.IndexOf(need) + by;
        if (to >= 0 && to < shown.Count) Owner.Do(e => e.MoveNeed(screen.List, title, Name, entry.Needs.ToList().IndexOf(shown[to]) - entry.Needs.ToList().IndexOf(need)));
    }

    [RelayCommand] private void MoveUp() => Move(-1);
    [RelayCommand] private void MoveDown() => Move(1);
    [RelayCommand] private void ReorderLinks(Reorder move) => LinkRowViewModel.Drop(move);

    [RelayCommand] private void CopyName() => Owner.CopyName(Name);
    [RelayCommand] private void Remove() => Owner.Do(e => e.RemoveNeed(screen.List, title, Name));
}
