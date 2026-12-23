using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.App.Controls;
using Sidecar.App.Services.Dialogs;
using Sidecar.Core.Lists;
using Sidecar.Core.Lists.Goals;

namespace Sidecar.App.ViewModels.Lists;

/// <summary>An entry on its list's own screen: a line that opens to its links, needs and notes.</summary>
public sealed partial class GoalRowViewModel(ListScreenViewModel screen, Goal goal) : ObservableObject
{
    private Goal goal = goal;
    private GoalDefinition entry => goal.Definition;
    private GoalListDefinition list => goal.List.Definition;
    private ListsViewModel Owner => screen.Owner;

    public string Title => entry.Title;
    public string Notes => entry.Notes.TrimEnd();
    public bool HasNotes => Notes.Length > 0;
    public bool HasNeeds => Needs.Count > 0;
    public ObservableCollection<GoalNeedViewModel> NiceNeeds { get; } = [];
    public bool HasNiceNeeds => NiceNeeds.Count > 0;
    public string NeedsHeading => $"Needs  {Needs.Count(n => n.IsMet)} of {Needs.Count}";
    public string NiceHeading => $"Nice to have  {NiceNeeds.Count(n => n.IsMet)} of {NiceNeeds.Count}, doesn't hold the goal back";

    /// <summary>What's part of it.</summary>
    public ObservableCollection<IncludedViewModel> Includes { get; } = [];
    public bool HasIncludes => Includes.Count > 0;
    /// <summary>The notes that link to it.</summary>
    public ObservableCollection<MentionViewModel> Mentions { get; } = [];
    public bool HasMentions => Mentions.Count > 0;
    private string? Within => FindIncludedBy() is { Count: > 0 } bigger ? "Part of " + string.Join(", ", bigger) : null;

    /// <summary>The names of what includes it directly: goals, then cards without a goal that include its card.</summary>
    private List<string> FindIncludedBy()
    {
        var goals = goal.IncludedBy.Select(bigger => bigger.Definition.Title);
        var ownCard = goal.Card is { } card && card.Goal?.Id == goal.Id ? card : null;
        var cards = ownCard?.IncludedBy.Where(bigger => bigger.Goal is null).Select(bigger => bigger.Name) ?? [];
        return goals.Concat(cards).ToList();
    }

    /// <summary>Where its name leads, besides its own links.</summary>
    public ObservableCollection<LinkChipViewModel> Found { get; } = [];
    public bool HasFound => Found.Count > 0;

    public GoalPlace Place => goal.Place;
    public bool CanStart => Place == GoalPlace.Later;
    public bool IsLater => Place == GoalPlace.Later;
    public bool IsWorking => Place == GoalPlace.Working;
    public bool HasCard => Owner.CardOf(entry) is not null;
    public bool CanConnect => !HasCard && Owner.HasCards;
    /// <summary>How much of all it takes is there.</summary>
    public string? CountText => IsFinished || goal.GetTotals() is not { Count: > 0 } needs ? null : $"{needs.Count(n => n.Met)} of {needs.Count}";
    public bool ShowsNeedHint => !HasNeeds && !HasNiceNeeds && !HasIncludes && Form is null;
    public bool ShowsActions => Form is null;
    public string AddNeedText => HasNeeds || HasNiceNeeds ? "Add a need" : "Add what it needs";
    public bool HasLinks => Links.Count > 0;
    public bool IsBare => !HasNotes && !HasNeeds && !HasNiceNeeds && !HasIncludes && !HasLinks && !HasMentions && Form is null;
    public ObservableCollection<LinkRowViewModel> Links { get; } = [];
    public ObservableCollection<GoalNeedViewModel> Needs { get; } = [];

    public bool IsFinished => goal.IsFinished;

    /// <summary>What's inside, while the entry is closed.</summary>
    public string Summary
    {
        get
        {
            var needs = goal.GetTotals();
            var missing = needs.Where(n => !n.Met).Select(n => n.Item.Name).ToList();
            var wanted = goal.Requirements.Where(n => n.Optional && !goal.IsMet(n)).Select(n => n.Name).ToList();
            return string.Join(" · ", new[]
            {
                Includes.Count == 0 ? null : "Includes " + Few(Includes.Select(i => i.Name)),
                Within,
                needs.Count == 0 || IsFinished ? null : missing.Count == 0 ? null : missing.Count == needs.Count ? "Needs " + Few(missing) : "Still needs " + Few(missing),
                IsFinished || missing.Count > 0 ? null : goal.FindBlockingGoals() is { Count: > 0 } first ? "Waiting for " + Few(first.Select(g => g.Definition.Title)) : needs.Count > 0 ? "Has everything" : null,
                !IsFinished ? null : wanted.Count > 0 ? "Still wants " + Few(wanted) : goal.Progress?.Date is { } day ? $"Finished {day:MMM d}" : null,
                Links.Count == 0 ? null : Links.Count == 1 ? "1 link" : $"{Links.Count} links",
                Notes.Split('\n')[0].Trim() is { Length: > 0 } line ? line : null,
            }.Where(s => s is not null));
        }
    }
    private static string Few(IEnumerable<string> names, int most = 3) => names.ToList() is var all && all.Count > most ? $"{string.Join(", ", all.Take(most))} and {all.Count - most} more" : string.Join(", ", all);
    public bool HasSummary => !IsOpen && Summary.Length > 0;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSummary))] private bool isOpen;
    partial void OnIsOpenChanged(bool value) => screen.TellOpened();
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsBare), nameof(ShowsNeedHint), nameof(ShowsActions))] private NeedFormViewModel? form;

    public void Update(Goal value)
    {
        goal = value;
        // Rows that stay are kept, so a row being dragged survives the files being read again.
        LinkRowViewModel.Sync(Links, screen, Title, null, Owner.OwnLinks(entry));
        Rows.Keep(Found, LinkChipViewModel.For(Owner.GoalLinks(entry).Except(entry.Links).Where(l => l != Owner.CardPage(entry)), "", Owner), l => l.Shows);
        foreach (var (rows, nice) in new[] { (Needs, false), (NiceNeeds, true) })
            Rows.Sync(rows, entry.Needs.Where(n => n.Optional == nice).ToList(), (r, n) => Names.Same(r.Name, n.Name), n => new GoalNeedViewModel(screen, goal, n), (r, n) => r.Update(screen, goal, n));
        IncludedViewModel.Sync(Includes, IncludedViewModel.For(Owner, goal));
        Rows.Keep(Mentions, Owner.MentionsOf(goal), m => m.Shows);
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand] private void ToggleOpen() => IsOpen = !IsOpen;

    [RelayCommand] private void Start() => Owner.Start(list, Title);
    [RelayCommand] private void PutInLater() => Owner.PutInLater(list, Title);
    [RelayCommand] private Task Include() => Owner.Include(goal);

    /// <summary>The goal's card is a web page, whose address is kept with the card.</summary>
    public bool HasCardPage => Owner.CardPage(entry) is not null;
    public string DoneText => IsFinished ? "Not finished after all" : "Done";

    [RelayCommand] private void OpenCard() => Owner.OpenCard?.Invoke(entry.Card!);
    [RelayCommand] private void OpenCardPage() { if (Owner.CardPage(entry) is { } page) Owner.Open(page); }
    [RelayCommand] private Task EditCardPage() => Owner.CardPage(entry) is { } page ? Owner.EditAddress(page, Owner.CardOf(entry)) : Task.CompletedTask;
    [RelayCommand] private void CopyName() => Owner.CopyName(Title);
    [RelayCommand] private Task MoveToList() => Owner.MoveToList(list, Title);

    [RelayCommand] private Task Connect() => Owner.Connect(goal);
    [RelayCommand] private void Disconnect() => Owner.DoWithCards(c => c.Disconnect(list, Title), () => $"{Title} isn't connected to its card anymore");

    [RelayCommand]
    private void ToggleDone()
    {
        if (IsFinished) Owner.Do(() => Owner.ProgressEditor.SetState(list, Title, false));
        else Owner.Finish(list, Title);
    }

    /// <summary>Its title, and the name it's looked up by.</summary>
    [RelayCommand]
    private async Task Edit()
    {
        var now = new GoalAnswer(Title, entry.Lookup ?? "");
        if (screen.GoalDialogs is null || await screen.GoalDialogs.EditGoal(now) is not { } to || to == now) return;
        if (to.Title == Title) Owner.Do(() => Owner.ListEditor.SetLookup(list, Title, to.Lookup));
        else if (Owner.RenameGoal(list, Title, to.Title, to.Lookup == now.Lookup ? null : to.Lookup) && screen.Goals.FirstOrDefault(e => Names.Same(e.Title, to.Title)) is { } renamed) renamed.IsOpen = IsOpen;
    }

    [RelayCommand]
    private async Task AddLink()
    {
        if (screen.GoalDialogs is null || await screen.GoalDialogs.EditLink(Title) is not { } link) return;
        if (Owner.Do(() => Owner.ListEditor.AddLink(list, Title, null, link))) IsOpen = true;
    }

    [RelayCommand]
    private void AddNeed()
    {
        IsOpen = true;
        var choice = new GoalChoice(screen.File, Title);
        Form = new NeedFormViewModel(Owner, [choice], choice, () => Form = null);
    }

    [RelayCommand]
    private async Task EditNotes()
    {
        if (screen.Questions is null || await screen.Questions.EditText("Notes", $"Notes for \"{Title}\":", Notes) is not { } text) return;
        if (Owner.Do(() => Owner.ListEditor.SetNotes(list, Title, text))) IsOpen = true;
    }

    [RelayCommand] private void ReorderLinks(Reorder move) => LinkRowViewModel.Drop(move);
    [RelayCommand] private void ReorderNeeds(Reorder move) => ((GoalNeedViewModel)move.Item).Move(move.To - move.From);

    [RelayCommand] private void MoveUp() => screen.Move(this, -1);
    [RelayCommand] private void MoveDown() => screen.Move(this, 1);

    [RelayCommand]
    private async Task Delete()
    {
        if (screen.Questions is null || !await screen.Questions.Confirm("Delete entry", $"Delete \"{Title}\" with its links, needs and notes? What you have stays.", "Delete")) return;
        Owner.Do(() => Owner.ListEditor.RemoveGoal(list, Title));
    }
}
