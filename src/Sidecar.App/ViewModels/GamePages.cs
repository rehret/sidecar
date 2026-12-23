using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Sidecar.App.ViewModels;

/// <summary>The game's pages in the sidebar, the one list links open in among them, and the one picked.</summary>
public sealed partial class GamePages : ObservableObject
{
    public ObservableCollection<PageViewModel> Pages { get; } = [];

    /// <summary>The page picked in the sidebar. It's on screen unless home, a list or the reference material is.</summary>
    [ObservableProperty] private PageViewModel? selected;

    public bool HasPages => Pages.Count > 0;
}
