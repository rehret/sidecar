using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.App.Controls;
using Sidecar.Core.Lists;

namespace Sidecar.App.ViewModels;

/// <summary>An entry on its list's own screen: a line that opens to its links, needs and notes.</summary>
public sealed partial class EntryRowViewModel(ListScreenViewModel screen, ListEntry entry) : ObservableObject
{
    private ListEntry entry = entry;
    private ListsViewModel Owner => screen.Owner;

    public string Title => entry.Title;
    public string Notes => entry.Notes.TrimEnd();
    public bool HasNotes => Notes.Length > 0;
    public bool HasNeeds => Needs.Count > 0;
    public ObservableCollection<EntryNeedViewModel> NiceNeeds { get; } = [];
    public bool HasNiceNeeds => NiceNeeds.Count > 0;
    public string NeedsHeading => $"Needs  {Needs.Count(n => n.IsMet)} of {Needs.Count}";
    public string NiceHeading => $"Nice to have  {NiceNeeds.Count(n => n.IsMet)} of {NiceNeeds.Count}, doesn't hold the goal back";

    /// <summary>What's part of it.</summary>
    public ObservableCollection<IncludedViewModel> Includes { get; } = [];
    public bool HasIncludes => Includes.Count > 0;
    /// <summary>The notes that link to it.</summary>
    public ObservableCollection<MentionViewModel> Mentions { get; } = [];
    public bool HasMentions => Mentions.Count > 0;
    private GoalNode Node => Owner.Track.NodeOf(screen.List, entry);
    private string? Within => Owner.Track.Bigger(Node) is { Count: > 0 } bigger ? "Part of " + string.Join(", ", bigger.Select(Owner.NameOf)) : null;

    /// <summary>Where its name leads, besides its own links.</summary>
    public ObservableCollection<LinkChipViewModel> Found { get; } = [];
    public bool HasFound => Found.Count > 0;

    public GoalPlace Place => Owner.Track.PlaceOf(screen.List, entry);
    public bool CanStart => Place is GoalPlace.Open or GoalPlace.Later;
    public bool IsLater => Place == GoalPlace.Later;
    public bool IsWorking => Place == GoalPlace.Working;
    public bool HasCard => Owner.CardOf(entry) is not null;
    /// <summary>How much of all it takes is there.</summary>
    public string? CountText => IsFinished || Owner.Track.Total(Node) is not { Count: > 0 } needs ? null : $"{needs.Count(n => n.Met)} of {needs.Count}";
    public bool ShowsNeedHint => !HasNeeds && !HasNiceNeeds && !HasIncludes && Form is null;
    public bool ShowsActions => Form is null;
    public string AddNeedText => HasNeeds || HasNiceNeeds ? "Add a need" : "Add what it needs";
    public bool HasLinks => Links.Count > 0;
    public bool IsBare => !HasNotes && !HasNeeds && !HasNiceNeeds && !HasIncludes && !HasLinks && !HasMentions && Form is null;
    public ObservableCollection<LinkRowViewModel> Links { get; } = [];
    public ObservableCollection<EntryNeedViewModel> Needs { get; } = [];

    public bool HasStages => screen.List.Stages.Count > 0;
    public IReadOnlyList<string> Stages => screen.List.Stages;
    public string Stage => Owner.StageLabel(screen.List, entry) ?? Stages.FirstOrDefault() ?? "";
    public bool IsFinished => Owner.Track.IsFinished(screen.List, entry);

    /// <summary>What's inside, while the entry is closed.</summary>
    public string Summary
    {
        get
        {
            var needs = Owner.Track.Total(Node);
            var missing = needs.Where(n => !n.Met).Select(n => n.Need.Name).ToList();
            var wanted = Owner.Track.OwnNeeds(entry).Where(n => n.Nice && !Owner.Track.IsMet(screen.List, entry, n)).Select(n => n.Name).ToList();
            return string.Join(" · ", new[]
            {
                Includes.Count == 0 ? null : "Includes " + Few(Includes.Select(i => i.Name)),
                Within,
                needs.Count == 0 || IsFinished ? null : missing.Count == 0 ? null : missing.Count == needs.Count ? "Needs " + Few(missing) : "Still needs " + Few(missing),
                IsFinished || missing.Count > 0 ? null : Owner.Track.WaitsFor(entry) is { Count: > 0 } first ? "Waiting for " + Few(first.Select(Owner.NameOf)) : needs.Count > 0 ? "Has everything" : null,
                !IsFinished ? null : wanted.Count > 0 ? "Still wants " + Few(wanted) : Owner.Track.ProgressOf(screen.List, entry)?.Date is { } day ? $"Finished {day:MMM d}" : null,
                Links.Count == 0 ? null : Links.Count == 1 ? "1 link" : $"{Links.Count} links",
                Notes.Split('\n')[0].Trim() is { Length: > 0 } line ? line : null,
            }.Where(s => s is not null));
        }
    }
    private static string Few(IEnumerable<string> names, int most = 3) => names.ToList() is var all && all.Count > most ? $"{string.Join(", ", all.Take(most))} and {all.Count - most} more" : string.Join(", ", all);
    public bool HasSummary => !IsOpen && Summary.Length > 0;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSummary))] private bool isOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsBare), nameof(ShowsNeedHint), nameof(ShowsActions))] private NeedFormViewModel? form;

    public void Update(ListEntry value)
    {
        entry = value;
        // Rows that stay are kept, so a row being dragged survives the files being read again.
        LinkRowViewModel.Sync(Links, screen, Title, null, Owner.OwnLinks(entry));
        Rows.Keep(Found, LinkChipViewModel.For(Owner.GoalLinks(entry).Except(entry.Links).Where(l => l != Owner.CardPage(entry)), "", Owner), l => l.Shows);
        foreach (var (rows, nice) in new[] { (Needs, false), (NiceNeeds, true) })
            Rows.Sync(rows, entry.Needs.Where(n => n.Nice == nice).ToList(), (r, n) => Names.Same(r.Name, n.Name), n => new EntryNeedViewModel(screen, entry, n), (r, n) => r.Update(screen, entry, n));
        var node = Node;
        Rows.Sync(Includes, Owner.Track.Smaller(node), (r, n) => r.IsFor(n), n => new IncludedViewModel(Owner, node, n), (r, n) => r.Update(node, n));
        Rows.Keep(Mentions, Owner.MentionsOf(screen.List, entry), m => m.Shows);
        OnPropertyChanged(string.Empty);
    }

    /// <summary>A goal with a card has a page of its own; others open up in place.</summary>
    [RelayCommand]
    private void ToggleOpen()
    {
        if (entry.Card is null || Owner.OpenCard?.Invoke(entry.Card) != true) IsOpen = !IsOpen;
    }

    [RelayCommand] private void Start() => Owner.Start(screen.List, Title);
    [RelayCommand] private void PutInLater() => Owner.PutInLater(screen.List, Title);
    [RelayCommand] private Task Include() => Owner.Include(Node);

    [RelayCommand]
    private async Task EditLookup()
    {
        if (screen.Dialogs is null || await screen.Dialogs.EditText("Look up as", $"The name to look \"{Title}\" up by. Leave it empty to use the title.", entry.LookupName, lines: 1) is not { } name) return;
        Owner.Do(e => e.SetLookup(screen.List, Title, name));
    }

    /// <summary>The goal's card is a web page, whose address is kept with the card.</summary>
    public bool HasCardPage => Owner.CardPage(entry) is not null;
    public string DoneText => IsFinished ? "Not finished after all" : screen.List.Stages.LastOrDefault() ?? "Done";

    [RelayCommand] private void OpenCard() => Owner.OpenCard?.Invoke(entry.Card!);
    [RelayCommand] private void OpenCardPage() { if (Owner.CardPage(entry) is { } page) Owner.Open(page); }
    [RelayCommand] private Task EditCardPage() => Owner.CardPage(entry) is { } page ? Owner.EditAddress(page, Owner.CardOf(entry)) : Task.CompletedTask;
    [RelayCommand] private void CopyName() => Owner.CopyName(Title);
    [RelayCommand] private Task MoveToList() => Owner.MoveToList(screen.List, Title);

    [RelayCommand] private void Disconnect() => Owner.DoWithCards(c => c.Disconnect(screen.List, Title), () => $"{Title} isn't connected to its card anymore");

    [RelayCommand]
    private void ToggleDone()
    {
        if (IsFinished) Owner.Do(e => e.SetState(screen.List, Title, null, false));
        else Owner.Finish(screen.List, Title);
    }

    public void SetStage(string stage) => Owner.SetStage(screen.List, Title, stage);

    [RelayCommand]
    private async Task Rename()
    {
        if (screen.Dialogs is null || await screen.Dialogs.AskText("Rename entry", "New title:", Title) is not { } title || title == Title) return;
        if (Owner.RenameGoal(screen.List, Title, title) && screen.Entries.FirstOrDefault(e => Names.Same(e.Title, title)) is { } renamed) renamed.IsOpen = IsOpen;
    }

    [RelayCommand]
    private async Task AddLink()
    {
        if (screen.Dialogs is null || await screen.Dialogs.EditLink(Title) is not { } link) return;
        if (Owner.Do(e => e.AddLink(screen.List, Title, null, link))) IsOpen = true;
    }

    [RelayCommand]
    private void AddNeed()
    {
        IsOpen = true;
        var choice = new EntryChoice(screen.File, Title);
        Form = new NeedFormViewModel(Owner, [choice], choice, () => Form = null);
    }

    [RelayCommand]
    private async Task EditNotes()
    {
        if (screen.Dialogs is null || await screen.Dialogs.EditText("Notes", $"Notes for \"{Title}\":", Notes) is not { } text) return;
        if (Owner.Do(e => e.SetNotes(screen.List, Title, text))) IsOpen = true;
    }

    [RelayCommand] private void ReorderLinks(Reorder move) => LinkRowViewModel.Drop(move);
    [RelayCommand] private void ReorderNeeds(Reorder move) => ((EntryNeedViewModel)move.Item).Move(move.To - move.From);

    [RelayCommand] private void MoveUp() => screen.Move(this, -1);
    [RelayCommand] private void MoveDown() => screen.Move(this, 1);

    [RelayCommand]
    private async Task Delete()
    {
        if (screen.Dialogs is null || !await screen.Dialogs.Confirm("Delete entry", $"Delete \"{Title}\" with its links, needs and notes? What you have stays.", "Delete")) return;
        Owner.Do(e => e.RemoveEntry(screen.List, Title));
    }
}
