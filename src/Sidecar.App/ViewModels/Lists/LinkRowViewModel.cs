using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.App.Controls;
using Sidecar.Core.Lists.Goals;

namespace Sidecar.App.ViewModels.Lists;

/// <summary>A link of an entry, or of one of its needs.</summary>
public sealed partial class LinkRowViewModel(ListScreenViewModel screen, string title, string? need, ListLink link)
{
    public string Label => link.Label;
    public string Url => link.Url;

    public static void Sync(ObservableCollection<LinkRowViewModel> rows, ListScreenViewModel screen, string title, string? need, IReadOnlyList<ListLink> links) =>
        Rows.Sync(rows, links, (r, l) => r.IsFor(l), l => new LinkRowViewModel(screen, title, need, l), (_, _) => { });

    private bool IsFor(ListLink other) => link == other;

    [RelayCommand] private void Open() => screen.Owner.Open(link);
    [RelayCommand] private void OpenInBrowser() => screen.Owner.OpenInBrowser(link);
    [RelayCommand] private void Copy() => screen.Owner.CopyAddress(link);
    [RelayCommand] private Task CopyTo() => screen.Owner.SendLink(screen.List.Definition, title, need, link, moves: false);
    [RelayCommand] private Task MoveTo() => screen.Owner.SendLink(screen.List.Definition, title, need, link, moves: true);

    [RelayCommand]
    private async Task Edit()
    {
        if (screen.GoalDialogs is null || await screen.GoalDialogs.EditLink(need ?? title, link) is not { } changed || changed == link) return;
        screen.Owner.Do(() => screen.Owner.ListEditor.UpdateLink(screen.List.Definition, title, need, link, changed));
    }

    public void Move(int by) => screen.Owner.Do(() => screen.Owner.ListEditor.MoveLink(screen.List.Definition, title, need, link, by));

    /// <summary>Drops a dragged link in its new place, among the links it belongs to.</summary>
    public static void Drop(Reorder move) => ((LinkRowViewModel)move.Item).Move(move.To - move.From);

    [RelayCommand] private void MoveUp() => Move(-1);
    [RelayCommand] private void MoveDown() => Move(1);
    [RelayCommand] private void Remove() => screen.Owner.Do(() => screen.Owner.ListEditor.RemoveLink(screen.List.Definition, title, need, link));
}
