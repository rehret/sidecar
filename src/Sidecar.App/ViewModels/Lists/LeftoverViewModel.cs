using CommunityToolkit.Mvvm.Input;
using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Lists.Needs;
using Sidecar.Core.Lists.Tracking;

namespace Sidecar.App.ViewModels.Lists;

/// <summary>Progress that matches nothing anymore: an entry's, or something had that no entry needs.</summary>
public sealed partial class LeftoverViewModel(ListScreenViewModel screen, string name, GoalProgress? entry, ItemKey? have)
{
    public string Name => name;
    public string Detail => entry is null ? "You have this, but nothing needs it" : $"{Stood(entry)}, but {(InThisList ? "it isn't in this list" : $"its list \"{entry.List}\" is gone")}";
    private static string Stood(GoalProgress p) => p.Place switch { GoalPlace.Finished => "Done", GoalPlace.Later => "For later", _ => "Being worked on" };
    private bool InThisList => string.Equals(entry?.List, screen.File, StringComparison.OrdinalIgnoreCase);
    public bool IsSame(LeftoverViewModel other) => name == other.Name && Detail == other.Detail;

    private List<ItemKey> Needs() => screen.Owner.Playthrough.Goals.SelectMany(goal => goal.Definition.Needs.Select(goal.Definition.GetItemKey))
        .Distinct().OrderBy(n => n.Label, StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>What it could belong to.</summary>
    public IReadOnlyList<string> Candidates() => entry is null ? Needs().Select(n => n.Label).ToList()
        : screen.List.Goals.Where(goal => goal.Progress is null or { IsPlain: true }).Select(goal => goal.Definition.Title).ToList();

    public void GiveTo(string target) => screen.Owner.Do(() =>
    {
        var progress = screen.Owner.ProgressEditor;
        if (entry is not null) progress.Reattach(screen.List.Definition, entry, target);
        else if (Needs().FirstOrDefault(n => n.Label == target) is { } need) progress.ReattachHave(have!, need);
    });

    [RelayCommand]
    private void Remove() => screen.Owner.Do(() => { if (entry is null) screen.Owner.ProgressEditor.SetHave(have!, 0); else screen.Owner.ProgressEditor.Forget(entry); });
}
