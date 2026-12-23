using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.App.Controls;
using Sidecar.App.Services.Dialogs;
using Sidecar.Core.Lists;
using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Lists.Tracking;

namespace Sidecar.App.ViewModels.Lists;

/// <summary>One whole list, shown in the center, where everything in it can be changed.</summary>
public sealed partial class ListScreenViewModel(ListsViewModel owner, GoalList list) : ObservableObject
{
    public ListsViewModel Owner => owner;
    public IQuestions? Questions => owner.Questions;
    public IGoalDialogs? GoalDialogs => owner.GoalDialogs;
    public GoalList List { get; private set; } = list;
    public string File => List.Definition.File;
    public string Name => List.Definition.Name;
    public bool Readable => List.Definition.Readable;
    public string? Problems => Shared().Concat(List.Definition.Problems).ToList() is { Count: > 0 } all ? string.Join("\n", all) : null;

    private ProgressAudit Audit => new(owner.Playthrough);

    private IEnumerable<string> Shared() => Audit.FindSharedCards().Where(s => s.Goals.Any(g => g.List.Definition.File == File)).Select(s =>
        $"{string.Join(" and ", s.Goals.Select(g => $"\"{g.Definition.Title}\""))} belong to the same card, \"{owner.CardWith(s.Card)?.Name ?? s.Card}\". Only the first one counts as the card's goal.");
    public bool IsEmpty => List.Definition is { Readable: true, Goals.Count: 0 };
    /// <summary>While the game has no look-up site, a list with something in it says what one would do.</summary>
    public bool OffersLookups => List.Definition is { Readable: true, Goals.Count: > 0 } && !owner.HasLookups;

    public ObservableCollection<GoalRowViewModel> Goals { get; } = [];

    // The same rows under their headings.
    public ObservableCollection<GoalRowViewModel> Working { get; } = [];
    public ObservableCollection<GoalRowViewModel> Later { get; } = [];
    public ObservableCollection<GoalRowViewModel> Finished { get; } = [];
    public bool HasLater => Later.Count > 0;
    public bool HasFinished => Finished.Count > 0;
    public bool NothingWorking => Working.Count == 0 && Later.Count > 0;
    public string WorkingHeading => $"Working on  {Working.Count}";
    public string LaterHeading => $"Later  {Later.Count}";
    public string FinishedHeading => $"Finished  {Finished.Count}";

    /// <summary>An address to look names up at, offered once the links here show one.</summary>
    public string? LookupOffer => owner.OfferedLookup is { } url && List.Definition.Goals.Count > 0
        ? $"Several links here only differ in the name. Sidecar can look up every goal and need without a link the same way, at {new Uri(Core.Config.LookupConfig.Sample(url)).Host}." : null;

    public ObservableCollection<LeftoverViewModel> Leftovers { get; } = [];
    public ObservableCollection<DisagreementViewModel> Disagreements { get; } = [];
    public bool HasLeftovers => Leftovers.Count > 0;

    // Who uses the list matters only once there's a second playthrough.
    public string? UsedBy => !owner.HasSeveral ? null
        : List.Definition.Shared ? "Every playthrough uses this list. What's done is kept apart for each." : $"Only {owner.ChosenFolder?.Name} uses this list.";
    public bool CanMakeOwn => owner.HasSeveral && List.Definition.Shared;
    public bool CanMakeShared => owner.HasSeveral && !List.Definition.Shared;
    public string MakeOwnText => $"Make a separate version for {owner.ChosenFolder?.Name}";

    private GoalRowViewModel? justAdded;
    [ObservableProperty] private string? newTitle = "";

    public void Update(GoalList list)
    {
        List = list;
        Rows.Sync(Goals, list.Goals, (r, goal) => Names.Same(r.Title, goal.Definition.Title), goal => new GoalRowViewModel(this, goal), (r, goal) => r.Update(goal));
        foreach (var (rows, place) in new[] { (Working, GoalPlace.Working), (Later, GoalPlace.Later), (Finished, GoalPlace.Finished) })
            Rows.Sync(rows, Goals.Where(e => e.Place == place).ToList(), ReferenceEquals, e => e, (_, _) => { });
        var audit = Audit;
        var left = audit.FindLeftoverProgress(list).Concat(audit.FindOrphanedProgress()).Select(p => new LeftoverViewModel(this, p.Title, p, null))
            .Concat(audit.FindUnneededHeld().Select(n => new LeftoverViewModel(this, n.Label, null, n))).ToList();
        Rows.Sync(Leftovers, left, (r, l) => r.IsSame(l), l => l, (_, _) => { });
        var disagreeing = audit.FindConsumedConflicts().Where(n => list.Definition.Goals.Any(e => e.Needs.Any(x => Names.Same(x.Name, n)))).ToList();
        Rows.Sync(Disagreements, disagreeing, (r, n) => r.Name == n, n => new DisagreementViewModel(owner, n), (_, _) => { });
        TellOpened();
        OnPropertyChanged(string.Empty);
    }

    public bool HasSeveral => Goals.Count > 1;
    private bool CanExpand => Goals.Any(e => !e.IsOpen);
    private bool CanCollapse => Goals.Any(e => e.IsOpen);
    [RelayCommand(CanExecute = nameof(CanExpand))] private void ExpandAll() => OpenAll(true);
    [RelayCommand(CanExecute = nameof(CanCollapse))] private void CollapseAll() => OpenAll(false);

    private void OpenAll(bool open)
    {
        foreach (var entry in Goals.ToList()) entry.IsOpen = open;
    }

    /// <summary>A goal opened up or closed, or there are others.</summary>
    internal void TellOpened()
    {
        ExpandAllCommand.NotifyCanExecuteChanged();
        CollapseAllCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void AddGoal() => Add(later: false);

    [RelayCommand]
    private void AddForLater() => Add(later: true);

    private void Add(bool later)
    {
        if (string.IsNullOrWhiteSpace(NewTitle)) return;
        string? title = null;
        if (!owner.DoWhole(() => { title = owner.ListEditor.AddGoal(List.Definition, NewTitle); if (later) owner.ProgressEditor.PutInLater(List.Definition, title); })) return;
        NewTitle = "";
        if (later) return;
        // Open, so the way to add needs is in view; the one before it closes again if it was left bare.
        if (justAdded is { IsBare: true }) justAdded.IsOpen = false;
        justAdded = Goals.FirstOrDefault(e => Names.Same(e.Title, title!));
        if (justAdded is not null) justAdded.IsOpen = true;
    }

    /// <summary>For a list where the things one goal takes were added as entries of their own.</summary>
    [RelayCommand]
    private async Task Group()
    {
        if (Questions is null || GoalDialogs is null) return;
        var plain = List.Definition.Goals.Where(e => e.Needs.Count == 0).Select(e => e.Title).ToList();
        if (plain.Count == 0) { await Questions.Inform("Group entries under a goal", "Only entries without needs of their own can be grouped, and this list has none."); return; }
        // A list made for one goal tends to be named after it.
        if (await GoalDialogs.GroupGoals(plain, List.Definition.Goals.Select(e => e.Title).ToList(), Name) is not { } choice) return;
        if (owner.Group(List.Definition, choice.Titles, choice.Goal) && Goals.FirstOrDefault(e => Names.Same(e.Title, Names.Clean(choice.Goal))) is { } goal) goal.IsOpen = true;
    }

    [RelayCommand] private void ReorderWorking(Reorder move) => Drop(move, Working);
    [RelayCommand] private void ReorderLater(Reorder move) => Drop(move, Later);
    [RelayCommand] private void ReorderFinished(Reorder move) => Drop(move, Finished);

    /// <summary>A section shows some of the list, so a place in it stands for the row that's there.</summary>
    private void Drop(Reorder move, ObservableCollection<GoalRowViewModel> shown) =>
        owner.Do(() => owner.ListEditor.MoveGoal(List.Definition, ((GoalRowViewModel)move.Item).Title, Goals.IndexOf(shown[move.To]) - Goals.IndexOf(shown[move.From])));

    public void Move(GoalRowViewModel row, int by)
    {
        var shown = row.Place switch { GoalPlace.Working => Working, GoalPlace.Later => Later, _ => Finished };
        var from = shown.IndexOf(row);
        if (from >= 0 && from + by >= 0 && from + by < shown.Count) Drop(new Reorder(row, from, from + by), shown);
    }

    [RelayCommand]
    private async Task Rename()
    {
        if (Questions is not null && await Questions.AskText("Rename list", "New name:", Name) is { } name && name != Name) owner.Do(() => owner.ListEditor.RenameList(List.Definition, name));
    }

    [RelayCommand]
    private async Task Delete()
    {
        if (Questions is null || !await Questions.Confirm("Delete list", $"Move \"{Name}\" to the Recycle Bin? What you've ticked is kept, in case you restore it.", "Delete")) return;
        owner.Do(() => owner.ListEditor.DeleteList(List.Definition));
    }

    [RelayCommand] private void MakeOwn() => owner.Do(() => owner.ListEditor.MakeOwn(List.Definition));
    [RelayCommand] private void MakeShared() => owner.Do(() => owner.ListEditor.MakeShared(List.Definition));
}
