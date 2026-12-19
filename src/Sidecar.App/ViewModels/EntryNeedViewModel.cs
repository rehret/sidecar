using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.App.Controls;
using Sidecar.Core.Lists;

namespace Sidecar.App.ViewModels;

/// <summary>A need on a list's own screen.</summary>
public sealed partial class EntryNeedViewModel(ListScreenViewModel screen, ListEntry entry, Need need) : ObservableObject
{
    private ListScreenViewModel screen = screen;
    private ListEntry entry = entry;
    private Need need = need;
    private string title => entry.Title;
    private Tracker Track => Owner.Track;
    private NeedRef Ref => Track.RefOf(entry, need);
    private ListsViewModel Owner => screen.Owner;
    private bool UsedUp => Track.IsUsedUp(need);
    public string Name => need.Name;
    public string Detail => string.Join(" · ", new[] { ShowsCount ? null : need.Amount?.ToString(), UsedUp ? "gets used up" : null, need.Part ? "only this goal" : null }.Where(s => s is not null));
    public string KindText => UsedUp ? "I keep it" : "It gets used up";
    public ObservableCollection<LinkRowViewModel> Links { get; } = [];

    // ---- having it ----

    public bool IsNice => need.Nice;
    private bool IsFinished => Track.IsFinished(screen.List, entry);
    public bool IsMet => Track.OwnNeeds(entry).FirstOrDefault(n => n.Need == Ref) is { } own && Track.IsMet(screen.List, entry, own);
    /// <summary>What a finished goal required was there when it was finished.</summary>
    public bool CanTick => !IsFinished || need.Nice;
    public bool ShowsCount => need.Count > 1 && !IsFinished;
    public string CountText => $"{Track.Have(Ref)} of {need.Count}";
    public bool CanAddOne => ShowsCount && !IsMet;

    /// <summary>Where its name leads, besides its own links.</summary>
    public ObservableCollection<LinkChipViewModel> Found { get; } = [];
    public string PartText => need.Part ? "Share it with other goals" : "Only for this goal";
    public string NiceText => need.Nice ? "Make it required" : "Make it nice to have";

    [RelayCommand]
    private void Toggle()
    {
        if (IsFinished && need.Nice && UsedUp)
        {
            if (IsMet) Owner.Do(e => e.Unspend(screen.List, title, Name));
            else if (Track.StillTakes(screen.List, entry, Ref) is { } open) Owner.Tick(open);
        }
        else if (CanTick) Owner.SetHave(Ref, IsMet ? 0 : need.Count);
        OnPropertyChanged(nameof(IsMet));   // the tick shows what's so, also when it didn't take
    }

    [RelayCommand] private void AddOne() => Owner.SetHave(Ref, Track.Have(Ref) + 1);

    [RelayCommand] private void SwitchPart() => Owner.Do(e => e.SetPart(screen.List, title, Name, !need.Part));
    [RelayCommand] private void SwitchNice() => Owner.Do(e => e.SetNice(screen.List, title, Name, !need.Nice));

    [RelayCommand]
    private async Task MoveToGoal()
    {
        if (screen.Dialogs is not { } dialogs) return;
        var others = Names.InOrder(screen.List.Entries.Select(e => e.Title).Where(t => !Names.Same(t, title)), t => t);
        if (others.Count == 0) await dialogs.Inform("Move to another goal", "This list has no other goal.");
        else if (await dialogs.Pick("Move to another goal", $"Which goal needs \"{Name}\"?", others) is { } at) Owner.Do(e => e.MoveNeedTo(screen.List, title, Name, others[at]));
    }

    public void Update(ListScreenViewModel nowScreen, ListEntry nowEntry, Need value)
    {
        (screen, entry) = (nowScreen, nowEntry);
        need = value;
        Rows.Keep(Found, LinkChipViewModel.For(Owner.LinksOf(Ref, need.Links).Except(need.Links), "", Owner), l => l.Shows);
        LinkRowViewModel.Sync(Links, screen, title, Name, need.Links);
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand]
    private async Task Rename()
    {
        if (screen.Dialogs is not { } dialogs || await dialogs.AskText("Rename need", "New name:", Name) is not { } name || name == Name) return;
        if (need.Part) { Owner.Do(e => e.RenameNeedHere(screen.List, title, Name, name)); return; }
        var users = Owner.Everywhere.Lists.SelectMany(l => l.Entries).Count(e => e.Needs.Any(n => !n.Part && Names.Same(n.Name, Name)));
        var where = users < 2 || Names.Same(name, Name) ? 0
            : await dialogs.Choose("Rename need", $"{users} entries need \"{Name}\".", $"Rename in all {users}", "Only here");
        if (where == 0) Owner.Do(e => e.RenameNeed(Name, name));
        else if (where == 1) Owner.Do(e => e.RenameNeedHere(screen.List, title, Name, name));
    }

    [RelayCommand]
    private async Task ChangeAmount()
    {
        if (screen.Dialogs is null || await screen.Dialogs.EditText("Amount", $"How many of \"{Name}\"? Leave it empty if the number doesn't matter.", need.Amount?.ToString() ?? "", lines: 1) is not { } text) return;
        int? amount = null;
        if (!string.IsNullOrWhiteSpace(text))
        {
            if (!int.TryParse(text.Trim(), out var typed)) { await screen.Dialogs.Inform("Amount", "The amount has to be a whole number."); return; }
            amount = typed;
        }
        Owner.Do(e => e.SetAmount(screen.List, title, Name, amount));
    }

    /// <summary>Applies everywhere it's needed: one name is one thing in a game, unless it's a part.</summary>
    [RelayCommand] private void SwitchKind() => Owner.Do(e => { if (need.Part) e.SetUsedUp(screen.List, title, Name, !UsedUp); else e.SetUsedUp(Name, !UsedUp); });

    [RelayCommand]
    private async Task AddLink()
    {
        if (screen.Dialogs is not null && await screen.Dialogs.EditLink(Name) is { } link) Owner.Do(e => e.AddLink(screen.List, title, Name, link));
    }

    /// <summary>Moves it among the needs it's shown with: the required ones, or the nice to have.</summary>
    public void Move(int by)
    {
        var shown = entry.Needs.Where(n => n.Nice == need.Nice).ToList();
        var to = shown.IndexOf(need) + by;
        if (to >= 0 && to < shown.Count) Owner.Do(e => e.MoveNeed(screen.List, title, Name, entry.Needs.ToList().IndexOf(shown[to]) - entry.Needs.ToList().IndexOf(need)));
    }

    [RelayCommand] private void MoveUp() => Move(-1);
    [RelayCommand] private void MoveDown() => Move(1);
    [RelayCommand] private void ReorderLinks(Reorder move) => LinkRowViewModel.Drop(move);

    [RelayCommand] private void CopyName() => Owner.CopyName(Name);
    [RelayCommand] private void Remove() => Owner.Do(e => e.RemoveNeed(screen.List, title, Name));
}
