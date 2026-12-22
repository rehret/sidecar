using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.Core.Lists;

namespace Sidecar.App.ViewModels;

/// <summary>One need in the panel, with a tick and, where amounts matter, a count.</summary>
public sealed partial class NeedRowViewModel(ListsViewModel owner, ItemShortfall need) : ObservableObject
{
    private ItemShortfall need = need;

    public ItemKey Need => need.Item;
    public ItemShortfall Open => need;
    public string Name => need.Name;
    public bool Met => need.Met;
    public bool Counted => need.Counted;
    public string CountText => need.Have.ToString(CultureInfo.CurrentCulture);
    public string TotalText => $"/ {need.Total}";
    public string For => string.Join(", ", need.For);
    public string ForTip => $"{For}\n{(Goals.Count > 1 ? "Pick one to open" : Goals is [var only] && owner.GoalLinks(only.Entry).Count == 0 ? "Show it" : "Open its page")}";
    /// <summary>The entries that need it, whose own links are a click away too.</summary>
    public IReadOnlyList<(GoalListDefinition List, GoalDefinition Entry)> Goals => owner.GoalsOf(need);
    /// <summary>An entry's title, with its list when another entry here has the same one.</summary>
    public string NameOf((GoalListDefinition List, GoalDefinition Entry) goal) =>
        Goals.Count(g => Names.Same(g.Entry.Title, goal.Entry.Title)) > 1 ? $"{goal.Entry.Title} ({goal.List.Name})" : goal.Entry.Title;
    /// <summary>A part says whose it is already.</summary>
    public bool ShowFor => !need.Item.IsPart && (!owner.IsFocused || Goals.Count > 1 || owner.Focus?.Id?.Title != For);
    public IReadOnlyList<ListLink> Links => owner.LinksOf(need.Item, need.Links);
    public bool HasLinks => Links.Count > 0;

    public void Update(ItemShortfall value)
    {
        var counted = need.Have != value.Have;
        need = value;
        foreach (var name in new[] { nameof(Name), nameof(Met), nameof(Counted), nameof(TotalText), nameof(For), nameof(ForTip), nameof(ShowFor), nameof(Links), nameof(HasLinks) }) OnPropertyChanged(name);
        if (counted) OnPropertyChanged(nameof(CountText));   // only then: it would replace a number being typed
    }

    /// <summary>Ticking means having enough; unticking means having none.</summary>
    [RelayCommand]
    private void Toggle() => owner.Tick(need);

    [RelayCommand]
    private void AddOne() { if (need.Have < int.MaxValue) owner.SetHave(need, need.Have + 1); }

    /// <summary>Takes a typed number. Anything else is ignored.</summary>
    public void SetCount(string? text)
    {
        if (!owner.Needs.Contains(this) && !owner.Nice.Contains(this)) return;   // the row went away with its game or playthrough
        if (int.TryParse(text, NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out var amount) && amount != need.Have)
            owner.SetHave(need, amount);
    }
}
