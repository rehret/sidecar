using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.Core.Lists;

namespace Sidecar.App.ViewModels;

/// <summary>One need in the panel, with a tick and, where amounts matter, a count.</summary>
public sealed partial class NeedRowViewModel(ListsViewModel owner, OpenNeed need) : ObservableObject
{
    private OpenNeed need = need;

    public string Name => need.Name;
    public bool Met => need.Met;
    public bool Counted => need.Counted;
    public string CountText => need.Have.ToString(CultureInfo.CurrentCulture);
    public string TotalText => $"/ {need.Total}";
    public string For => string.Join(", ", need.For);
    public string ForTip => $"{For}\nOpen {(Goals.Count == 1 && Goals[0].Entry.Links.Count == 0 ? "it in its list" : "its page")}";
    /// <summary>The entries that need it, whose own links are a click away too.</summary>
    public IReadOnlyList<(GameList List, ListEntry Entry)> Goals => owner.GoalsOf(need);
    public bool ShowFor => !owner.IsFocused;
    public IReadOnlyList<ListLink> Links => need.Links;
    public bool HasLinks => Links.Count > 0;

    public void Update(OpenNeed value)
    {
        var counted = need.Have != value.Have;
        need = value;
        foreach (var name in new[] { nameof(Name), nameof(Met), nameof(Counted), nameof(TotalText), nameof(For), nameof(ForTip), nameof(ShowFor), nameof(Links), nameof(HasLinks) }) OnPropertyChanged(name);
        if (counted) OnPropertyChanged(nameof(CountText));   // only then: it would replace a number being typed
    }

    /// <summary>Ticking means having enough; unticking means having none.</summary>
    [RelayCommand]
    private void Toggle() => owner.SetHave(need, need.Met ? 0 : need.Total);

    [RelayCommand]
    private void AddOne() { if (need.Have < int.MaxValue) owner.SetHave(need, need.Have + 1); }

    /// <summary>Takes a typed number. Anything else is ignored.</summary>
    public void SetCount(string? text)
    {
        if (!owner.Needs.Contains(this)) return;   // the row went away with its game or playthrough
        if (int.TryParse(text, NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out var amount) && amount != need.Have)
            owner.SetHave(need, amount);
    }
}
