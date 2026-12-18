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
    public bool ShowsNeedHint => !HasNeeds && Form is null;
    public bool ShowsActions => Form is null;
    public string AddNeedText => HasNeeds ? "Add a need" : "Add what it needs";
    public bool HasLinks => Links.Count > 0;
    public bool IsBare => !HasNotes && !HasNeeds && !HasLinks && Form is null;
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
            var own = Owner.Track.OwnNeeds(entry);
            var have = own.Count(n => Owner.Track.Have(n.Name) >= n.Count);
            return string.Join(" · ", new[]
            {
                own.Count == 0 || IsFinished ? null : have == own.Count ? "Has everything" : $"Has {have} of {own.Count} needs",
                Links.Count == 0 ? null : Links.Count == 1 ? "1 link" : $"{Links.Count} links",
                Notes.Split('\n')[0].Trim() is { Length: > 0 } line ? line : null,
            }.Where(s => s is not null));
        }
    }
    public bool HasSummary => !IsOpen && Summary.Length > 0;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSummary))] private bool isOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsBare), nameof(ShowsNeedHint), nameof(ShowsActions))] private NeedFormViewModel? form;

    public void Update(ListEntry value)
    {
        entry = value;
        // Rows that stay are kept, so a row being dragged survives the files being read again.
        LinkRowViewModel.Sync(Links, screen, Title, null, entry.Links);
        Rows.Sync(Needs, entry.Needs, (r, n) => Names.Same(r.Name, n.Name), n => new EntryNeedViewModel(screen, Title, n), (r, n) => r.Update(n));
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand] private void ToggleOpen() => IsOpen = !IsOpen;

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
        if (Owner.Do(e => e.RenameEntry(screen.List, Title, title)) && screen.Entries.FirstOrDefault(e => Names.Same(e.Title, title)) is { } renamed) renamed.IsOpen = IsOpen;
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

    [RelayCommand] private void MoveUp() => Owner.Do(e => e.MoveEntry(screen.List, Title, -1));
    [RelayCommand] private void MoveDown() => Owner.Do(e => e.MoveEntry(screen.List, Title, 1));

    [RelayCommand]
    private async Task Delete()
    {
        if (screen.Dialogs is null || !await screen.Dialogs.Confirm("Delete entry", $"Delete \"{Title}\" with its links, needs and notes? What you have stays.", "Delete")) return;
        Owner.Do(e => e.RemoveEntry(screen.List, Title));
    }
}
