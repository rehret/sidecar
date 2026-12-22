using CommunityToolkit.Mvvm.Input;
using Sidecar.Core.Lists;

namespace Sidecar.App.ViewModels;

/// <summary>Progress that matches nothing anymore: an entry's, or something had that no entry needs.</summary>
public sealed partial class LeftoverViewModel(ListScreenViewModel screen, string name, EntryProgress? entry, NeedRef? have)
{
    private Tracker Track => screen.Owner.Track;
    public string Name => name;
    public string Detail => entry is null ? "You have this, but nothing needs it" : $"{Stood(entry)}, but {(InThisList ? "it isn't in this list" : $"its list \"{entry.List}\" is gone")}";
    private static string Stood(EntryProgress p) => p.Place switch { GoalPlace.Finished => "Done", GoalPlace.Later => "For later", _ => "Being worked on" };
    private bool InThisList => string.Equals(entry?.List, screen.File, StringComparison.OrdinalIgnoreCase);
    public bool IsSame(LeftoverViewModel other) => name == other.Name && Detail == other.Detail;

    private List<NeedRef> Needs() => Track.Lists.SelectMany(l => l.Entries).SelectMany(e => e.Needs.Select(n => Track.GetNeedRef(e, n)))
        .Distinct().OrderBy(n => n.Label, StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>What it could belong to.</summary>
    public IReadOnlyList<string> Candidates() => entry is null ? Needs().Select(n => n.Label).ToList()
        : screen.List.Entries.Where(e => Track.FindProgress(screen.List, e) is null or { IsPlain: true }).Select(e => e.Title).ToList();

    public void GiveTo(string target) => screen.Owner.Do(e =>
    {
        if (entry is not null) e.Reattach(screen.List, entry, target);
        else if (Needs().FirstOrDefault(n => n.Label == target) is { } need) e.ReattachHave(have!, need);
    });

    [RelayCommand]
    private void Remove() => screen.Owner.Do(e => { if (entry is null) e.SetHave(have!, 0); else e.Forget(entry); });
}
