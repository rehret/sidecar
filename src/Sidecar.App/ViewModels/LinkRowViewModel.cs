using CommunityToolkit.Mvvm.Input;
using Sidecar.Core.Lists;

namespace Sidecar.App.ViewModels;

/// <summary>A link of an entry, or of one of its needs.</summary>
public sealed partial class LinkRowViewModel(ListScreenViewModel screen, string title, string? need, ListLink link)
{
    public string Label => link.Label;
    public string Url => link.Url;
    [RelayCommand] private void Open() => screen.Owner.Open(link);

    [RelayCommand]
    private async Task Edit()
    {
        if (screen.Dialogs is null || await screen.Dialogs.EditLink(need ?? title, link) is not { } changed || changed == link) return;
        screen.Owner.Do(e => e.UpdateLink(screen.List, title, need, link, changed));
    }

    [RelayCommand] private void MoveUp() => screen.Owner.Do(e => e.MoveLink(screen.List, title, need, link, -1));
    [RelayCommand] private void MoveDown() => screen.Owner.Do(e => e.MoveLink(screen.List, title, need, link, 1));
    [RelayCommand] private void Remove() => screen.Owner.Do(e => e.RemoveLink(screen.List, title, need, link));
}
