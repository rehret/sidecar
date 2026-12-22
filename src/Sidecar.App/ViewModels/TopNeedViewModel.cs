using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.Core.Lists;

namespace Sidecar.App.ViewModels;

/// <summary>A need of the goal opened up on home.</summary>
public sealed partial class TopNeedViewModel(ListsViewModel owner, ItemShortfall need) : ObservableObject
{
    private ItemShortfall need = need;

    public ItemKey Need => need.Need;
    public ItemShortfall Open => need;
    public string Name => need.Name;
    public bool Met => need.Met;
    public bool CanAddOne => need.Counted && !need.Met;
    public bool Counted => need.Counted;
    public string CountText => $"{need.Have} / {need.Total}";
    public ObservableCollection<LinkChipViewModel> Links { get; } = [];

    public void Update(ItemShortfall value, string game)
    {
        need = value;
        Rows.Keep(Links, LinkChipViewModel.For(owner.LinksOf(need.Need, need.Links), game, owner), l => l.Shows);
        OnPropertyChanged(string.Empty);
    }

    /// <summary>Ticking means having enough; unticking means having none.</summary>
    [RelayCommand] private void Toggle() => owner.Tick(need);
    [RelayCommand] private void AddOne() => owner.SetHave(need, need.Have + 1);
}
