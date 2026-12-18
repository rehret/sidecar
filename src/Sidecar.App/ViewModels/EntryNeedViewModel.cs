using CommunityToolkit.Mvvm.Input;
using Sidecar.Core.Lists;

namespace Sidecar.App.ViewModels;

/// <summary>A need on a list's own screen.</summary>
public sealed partial class EntryNeedViewModel(ListScreenViewModel screen, string title, Need need)
{
    private ListsViewModel Owner => screen.Owner;
    private bool UsedUp => Owner.Track.IsUsedUp(need.Name) == true;
    public string Name => need.Name;
    public string Detail => string.Join(" · ", new[] { need.Amount?.ToString(), UsedUp ? "gets used up" : null }.Where(s => s is not null));
    public string KindText => UsedUp ? "I keep it" : "It gets used up";
    public IReadOnlyList<LinkRowViewModel> Links { get; } = need.Links.Select(l => new LinkRowViewModel(screen, title, need.Name, l)).ToList();

    [RelayCommand]
    private async Task Rename()
    {
        if (screen.Dialogs is not { } dialogs || await dialogs.AskText("Rename need", "New name:", Name) is not { } name || name == Name) return;
        var users = Owner.Everywhere.Lists.SelectMany(l => l.Entries).Count(e => e.Needs.Any(n => Names.Same(n.Name, Name)));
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

    /// <summary>Applies everywhere it's needed: one name is one thing in a game.</summary>
    [RelayCommand] private void SwitchKind() => Owner.Do(e => e.SetUsedUp(Name, !UsedUp));

    [RelayCommand]
    private async Task AddLink()
    {
        if (screen.Dialogs is not null && await screen.Dialogs.EditLink(Name) is { } link) Owner.Do(e => e.AddLink(screen.List, title, Name, link));
    }

    [RelayCommand] private void Remove() => Owner.Do(e => e.RemoveNeed(screen.List, title, Name));
}
