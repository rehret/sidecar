using CommunityToolkit.Mvvm.Input;
using Sidecar.Core.Lists;

namespace Sidecar.App.ViewModels;

/// <summary>Progress that matches nothing anymore: an entry's, or something had that no entry needs.</summary>
public sealed partial class LeftoverViewModel(ListScreenViewModel screen, string name, EntryProgress? entry)
{
    public string Name => name;
    public string Detail => entry is null ? "You have this, but nothing needs it" : $"{entry.Stage ?? "Done"}, but {(InThisList ? "it isn't in this list" : $"its list \"{entry.List}\" is gone")}";
    private bool InThisList => string.Equals(entry?.List, screen.File, StringComparison.OrdinalIgnoreCase);
    public bool IsSame(LeftoverViewModel other) => name == other.Name && Detail == other.Detail;

    /// <summary>What it could belong to.</summary>
    public IReadOnlyList<string> Candidates() => entry is null ? ListsViewModel.NamesIn(screen.Owner.Track)
        : screen.List.Entries.Where(e => screen.Owner.Track.ProgressOf(screen.List, e) is null).Select(e => e.Title).ToList();

    public void GiveTo(string target) => screen.Owner.Do(e =>
    {
        if (entry is null) e.ReattachHave(name, target); else e.Reattach(screen.List, entry, target);
    });

    [RelayCommand]
    private void Remove() => screen.Owner.Do(e => { if (entry is null) e.SetHave(name, 0); else e.Forget(entry); });
}
