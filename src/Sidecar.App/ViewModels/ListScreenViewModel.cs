using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.App.Controls;
using Sidecar.App.Services;
using Sidecar.Core.Lists;

namespace Sidecar.App.ViewModels;

/// <summary>One whole list, shown in the center, where everything in it can be changed.</summary>
public sealed partial class ListScreenViewModel(ListsViewModel owner, GameList list) : ObservableObject
{
    public ListsViewModel Owner => owner;
    public IDialogs? Dialogs => owner.Dialogs;
    public GameList List { get; private set; } = list;
    public string File => List.File;
    public string Name => List.Name;
    public bool Readable => List.Readable;
    public string? Problems => Shared().Concat(List.Problems).ToList() is { Count: > 0 } all ? string.Join("\n", all) : null;

    private IEnumerable<string> Shared() => owner.Track.SharedCards().Where(s => s.Goals.Any(g => g.List.File == File)).Select(s =>
        $"{string.Join(" and ", s.Goals.Select(g => $"\"{g.Entry.Title}\""))} belong to the same card, \"{owner.CardWith(s.Card)?.Name ?? s.Card}\". Only the first one counts as the card's goal.");
    public bool IsEmpty => List is { Readable: true, Entries.Count: 0 };
    /// <summary>While the game has no look-up site, a list with something in it says what one would do.</summary>
    public bool OffersLookups => List is { Readable: true, Entries.Count: > 0 } && !owner.HasLookups;

    public ObservableCollection<EntryRowViewModel> Entries { get; } = [];

    // The same rows under headings, once one of the goals was started.
    public ObservableCollection<EntryRowViewModel> Working { get; } = [];
    public ObservableCollection<EntryRowViewModel> Later { get; } = [];
    public ObservableCollection<EntryRowViewModel> Finished { get; } = [];
    public bool HasSections => owner.Track.HasSections(List);
    public bool HasNoSections => !HasSections;
    public bool HasLater => HasSections && Later.Count > 0;
    public bool HasFinished => HasSections && Finished.Count > 0;
    public bool NothingWorking => HasSections && Working.Count == 0;
    public string WorkingHeading => $"Working on  {Working.Count}";
    public string LaterHeading => $"Later  {Later.Count}";
    public string FinishedHeading => $"Finished  {Finished.Count}";
    public string AddText => HasSections ? "Add to Later" : "Add";

    /// <summary>An address to look names up at, offered once the links here show one.</summary>
    public string? LookupOffer => owner.OfferedLookup is { } url && List.Entries.Count > 0
        ? $"Several links here only differ in the name. Sidecar can look up every goal and need without a link the same way, at {new Uri(Core.Config.LookupConfig.Sample(url)).Host}." : null;

    public ObservableCollection<LeftoverViewModel> Leftovers { get; } = [];
    public ObservableCollection<DisagreementViewModel> Disagreements { get; } = [];
    public bool HasLeftovers => Leftovers.Count > 0;

    // Who uses the list matters only once there's a second playthrough.
    public string? UsedBy => !owner.HasSeveral ? null
        : List.Shared ? "Every playthrough uses this list. What's done is kept apart for each." : $"Only {owner.Playthrough?.Name} uses this list.";
    public bool CanMakeOwn => owner.HasSeveral && List.Shared;
    public bool CanMakeShared => owner.HasSeveral && !List.Shared;
    public string MakeOwnText => $"Make a separate version for {owner.Playthrough?.Name}";

    private EntryRowViewModel? justAdded;
    [ObservableProperty] private string? newTitle = "";

    public void Update(GameList list)
    {
        List = list;
        Rows.Sync(Entries, list.Entries, (r, e) => Names.Same(r.Title, e.Title), e => new EntryRowViewModel(this, e), (r, e) => r.Update(e));
        foreach (var (rows, place) in new[] { (Working, GoalPlace.Working), (Later, GoalPlace.Later), (Finished, GoalPlace.Finished) })
            Rows.Sync(rows, Entries.Where(e => e.Place == place).ToList(), ReferenceEquals, e => e, (_, _) => { });
        var left = owner.Track.Leftovers(list).Concat(owner.Track.Orphans()).Select(p => new LeftoverViewModel(this, p.Title, p, null))
            .Concat(owner.Track.UnneededHave().Select(n => new LeftoverViewModel(this, n.Label, null, n))).ToList();
        Rows.Sync(Leftovers, left, (r, l) => r.IsSame(l), l => l, (_, _) => { });
        var disagreeing = owner.Track.Disagreements().Where(n => list.Entries.Any(e => e.Needs.Any(x => Names.Same(x.Name, n)))).ToList();
        Rows.Sync(Disagreements, disagreeing, (r, n) => r.Name == n, n => new DisagreementViewModel(owner, n), (_, _) => { });
        TellOpened();
        OnPropertyChanged(string.Empty);
    }

    public bool HasSeveral => Entries.Count > 1;
    private bool CanExpand => Entries.Any(e => !e.IsOpen);
    private bool CanCollapse => Entries.Any(e => e.IsOpen);
    [RelayCommand(CanExecute = nameof(CanExpand))] private void ExpandAll() => OpenAll(true);
    [RelayCommand(CanExecute = nameof(CanCollapse))] private void CollapseAll() => OpenAll(false);

    private void OpenAll(bool open)
    {
        foreach (var entry in Entries.ToList()) entry.IsOpen = open;
    }

    /// <summary>A goal opened up or closed, or there are others.</summary>
    internal void TellOpened()
    {
        ExpandAllCommand.NotifyCanExecuteChanged();
        CollapseAllCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void AddEntry() => Add(start: false);

    [RelayCommand]
    private void AddAndStart() => Add(start: true);

    private void Add(bool start)
    {
        if (string.IsNullOrWhiteSpace(NewTitle)) return;
        string? title = null;
        if (!owner.Do(e => title = e.AddEntry(List, NewTitle))) return;
        NewTitle = "";
        if (start) owner.Start(List, title!);
        // Open, so the way to add needs is in view; the one before it closes again if it was left bare.
        if (justAdded is { IsBare: true }) justAdded.IsOpen = false;
        justAdded = Entries.FirstOrDefault(e => Names.Same(e.Title, title!));
        if (justAdded is not null) justAdded.IsOpen = true;
    }

    /// <summary>For a list where the things one goal takes were added as entries of their own.</summary>
    [RelayCommand]
    private async Task Group()
    {
        if (Dialogs is null) return;
        var plain = List.Entries.Where(e => e.Needs.Count == 0).Select(e => e.Title).ToList();
        if (plain.Count == 0) { await Dialogs.Inform("Group entries under a goal", "Only entries without needs of their own can be grouped, and this list has none."); return; }
        // A list made for one goal tends to be named after it.
        if (await Dialogs.GroupEntries(plain, List.Entries.Select(e => e.Title).ToList(), Name) is not { } choice) return;
        if (owner.Group(List, choice.Titles, choice.Goal) && Entries.FirstOrDefault(e => Names.Same(e.Title, Names.Clean(choice.Goal))) is { } goal) goal.IsOpen = true;
    }

    [RelayCommand]
    private void ReorderEntries(Reorder move) => Drop(move, Entries);
    [RelayCommand] private void ReorderWorking(Reorder move) => Drop(move, Working);
    [RelayCommand] private void ReorderLater(Reorder move) => Drop(move, Later);
    [RelayCommand] private void ReorderFinished(Reorder move) => Drop(move, Finished);

    /// <summary>A section shows some of the list, so a place in it stands for the row that's there.</summary>
    private void Drop(Reorder move, ObservableCollection<EntryRowViewModel> shown) =>
        owner.Do(e => e.MoveEntry(List, ((EntryRowViewModel)move.Item).Title, Entries.IndexOf(shown[move.To]) - Entries.IndexOf(shown[move.From])));

    public void Move(EntryRowViewModel row, int by)
    {
        var shown = !HasSections ? Entries : row.Place switch { GoalPlace.Working => Working, GoalPlace.Later => Later, _ => Finished };
        var from = shown.IndexOf(row);
        if (from >= 0 && from + by >= 0 && from + by < shown.Count) Drop(new Reorder(row, from, from + by), shown);
    }

    [RelayCommand] private void ShowEverything() => owner.ShowEverything(List);

    [RelayCommand]
    private async Task Rename()
    {
        if (Dialogs is not null && await Dialogs.AskText("Rename list", "New name:", Name) is { } name && name != Name) owner.Do(e => e.RenameList(List, name));
    }

    [RelayCommand]
    private async Task EditStages()
    {
        if (Dialogs is null || await Dialogs.EditText("Stages", "The steps an entry goes through, one per line. The last one means finished. Leave it empty for entries you just tick off.",
            string.Join("\n", List.Stages)) is not { } text) return;
        owner.Do(e => e.SetStages(List, text.Split('\n').Select(s => s.Trim()).Where(s => s.Length > 0).ToList()));
    }

    [RelayCommand]
    private async Task Delete()
    {
        if (Dialogs is null || !await Dialogs.Confirm("Delete list", $"Move \"{Name}\" to the Recycle Bin? What you've ticked is kept, in case you restore it.", "Delete")) return;
        owner.Do(e => e.DeleteList(List));
    }

    [RelayCommand] private void MakeOwn() => owner.Do(e => e.MakeOwn(List));
    [RelayCommand] private void MakeShared() => owner.Do(e => e.MakeShared(List));
}
