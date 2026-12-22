using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.Core.Lists;

namespace Sidecar.App.ViewModels;

/// <summary>Something that a goal or card includes, shown on the bigger one with its own links and needs.</summary>
public sealed partial class IncludedViewModel(ListsViewModel owner, GoalNode bigger, GoalNode node) : ObservableObject
{
    private GoalNode bigger = bigger, node = node;

    public bool IsFor(GoalNode other) => node == other;
    public string Name => owner.NameOf(node);
    private GoalPlace? Place => node.Entry is null ? null : owner.Track.Status.GetPlace(node.List!, node.Entry);
    public string Detail
    {
        get
        {
            var place = Place switch { GoalPlace.Finished => "Finished", GoalPlace.Working => "Working on it", GoalPlace.Later => "Later", null => owner.CardWith(node.Card)?.File is null ? "Web page" : "Reference", _ => null };
            var needs = owner.Track.Requirements.GetTotals(node);
            return string.Join(" · ", new[] { place, needs.Count == 0 || Place == GoalPlace.Finished ? null : $"{needs.Count(n => n.Met)} of {needs.Count}" }.Where(t => t is not null));
        }
    }
    public bool HasDetail => Detail.Length > 0;
    public bool CanStart => Place == GoalPlace.Later;
    public ObservableCollection<EntryNeedViewModel> Needs { get; } = [];
    public ObservableCollection<LinkChipViewModel> Links { get; } = [];

    public void Update(GoalNode nowBigger, GoalNode nowNode)
    {
        (bigger, node) = (nowBigger, nowNode);
        if (node.Entry is { } entry)
        {
            var screen = new ListScreenViewModel(owner, node.List!);
            Rows.Sync(Needs, entry.Needs, (r, n) => Names.Same(r.Name, n.Name), n => new EntryNeedViewModel(screen, entry, n), (r, n) => r.Update(screen, entry, n));
            Rows.Keep(Links, LinkChipViewModel.For(owner.GoalLinks(entry), "", owner), l => l.Shows);
        }
        else
        {
            Needs.Clear();
            Rows.Keep(Links, owner.CardWith(node.Card) is { File: null } page ? LinkChipViewModel.For(owner.Look.Choose(LookUps.BeforeColon(page.Name), [new ListLink(page.Name, page.Url!)], []), "", owner) : [], l => l.Shows);
        }
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand]
    private void Open()
    {
        if (node.Entry is not null) owner.OpenGoal(node.List!, node.Entry);
        else if (node.Card is { } card) owner.OpenCard?.Invoke(card);
    }

    [RelayCommand] private void Start() { if (node.Entry is not null) owner.Start(node.List!, node.Entry.Title); }
    [RelayCommand] private void CopyName() => owner.CopyName(Name);
    [RelayCommand] private void TakeOut() => owner.Exclude(bigger, node);
}
