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
    public string? Problems => List.Problems.Count == 0 ? null : string.Join("\n", List.Problems);
    public bool IsEmpty => List is { Readable: true, Entries.Count: 0 };

    public ObservableCollection<EntryRowViewModel> Entries { get; } = [];
    public ObservableCollection<LeftoverViewModel> Leftovers { get; } = [];
    public ObservableCollection<DisagreementViewModel> Disagreements { get; } = [];
    public bool HasLeftovers => Leftovers.Count > 0;

    // Who uses the list matters only once there's a second playthrough.
    public string? UsedBy => !owner.HasSeveral ? null
        : List.Shared ? "Every playthrough uses this list. What's done is kept apart for each." : $"Only {owner.Playthrough?.Name} uses this list.";
    public bool CanMakeOwn => owner.HasSeveral && List.Shared;
    public bool CanMakeShared => owner.HasSeveral && !List.Shared;
    public string MakeOwnText => $"Make a separate version for {owner.Playthrough?.Name}";

    [ObservableProperty] private string? newTitle = "";

    public void Update(GameList list)
    {
        List = list;
        Rows.Sync(Entries, list.Entries, (r, e) => Names.Same(r.Title, e.Title), e => new EntryRowViewModel(this, e), (r, e) => r.Update(e));
        var left = owner.Track.Leftovers(list).Concat(owner.Track.Orphans()).Select(p => new LeftoverViewModel(this, p.Title, p))
            .Concat(owner.Track.UnneededHave().Select(n => new LeftoverViewModel(this, n, null))).ToList();
        Rows.Sync(Leftovers, left, (r, l) => r.IsSame(l), l => l, (_, _) => { });
        var disagreeing = owner.Track.Disagreements().Where(n => list.Entries.Any(e => e.Needs.Any(x => Names.Same(x.Name, n)))).ToList();
        Rows.Sync(Disagreements, disagreeing, (r, n) => r.Name == n, n => new DisagreementViewModel(owner, n), (_, _) => { });
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand]
    private void AddEntry()
    {
        if (string.IsNullOrWhiteSpace(NewTitle)) return;
        if (owner.Do(e => e.AddEntry(List, NewTitle))) NewTitle = "";
    }

    [RelayCommand]
    private void ReorderEntries(Reorder move) => owner.Do(e => e.MoveEntry(List, ((EntryRowViewModel)move.Item).Title, move.To - move.From));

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
