using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.Core.Lists;

namespace Sidecar.App.ViewModels;

/// <summary>An unfinished entry in the panel: one that has everything, or one without needs.</summary>
public sealed partial class OpenEntryViewModel(ListsViewModel owner, GameList list, ListEntry entry) : ObservableObject
{
    public GameList List { get; private set; } = list;
    public ListEntry Entry { get; private set; } = entry;
    public string Title => Entry.Title;
    public bool Ready => owner.Track.Required(Entry).Count > 0;
    /// <summary>Where its title leads.</summary>
    public IReadOnlyList<ListLink> Links => owner.GoalLinks(Entry);
    public string Detail => string.Join(" · ", new[] { Ready ? "Has everything" : null, owner.StageLabel(List, Entry), Entry.Notes.Split('\n')[0].Trim() }.Where(s => !string.IsNullOrEmpty(s)));
    public bool HasDetail => Detail.Length > 0;
    public string FinishText => List.Stages.LastOrDefault() ?? "Done";
    /// <summary>With more than two stages, finishing isn't the only step worth a click here.</summary>
    public bool OffersStages => List.Stages.Count > 2;

    public bool IsFor(GameList list, ListEntry entry) => new EntryId(List.File, Title) == new EntryId(list.File, entry.Title);

    public void Update(GameList list, ListEntry entry)
    {
        (List, Entry) = (list, entry);
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand] private void Finish() => owner.Finish(List, Title);
    public void SetStage(string stage) => owner.SetStage(List, Title, stage);
    public void Open(ListLink link) => owner.Open(link);
    public void Show() => owner.OpenGoal(List, Entry);
}
