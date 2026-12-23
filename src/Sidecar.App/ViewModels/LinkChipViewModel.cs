using CommunityToolkit.Mvvm.Input;
using Sidecar.App.ViewModels.Lists;
using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Lists.Lookups;

namespace Sidecar.App.ViewModels;

/// <summary>A link under a short name.</summary>
public sealed partial class LinkChipViewModel(string name, ListLink link, ListsViewModel owner)
{
    /// <summary>Everything that makes this link differ from another.</summary>
    public object Shows => (name, link);
    public string Name => name;
    public string Url => link.Url;
    public string Tip => $"{(link.Title is null ? link.Url : $"{link.Title}\n{link.Url}")}\nRight-click for more";
    /// <summary>It was found by name, so it can be the wrong page.</summary>
    public bool IsFound => owner.Look.Open(link).For is not null;

    /// <summary>Its address is kept somewhere that isn't a goal's own links: with its card, or with the name.</summary>
    public bool CanEdit => IsFound || owner.CardAt(link) is not null;

    [RelayCommand] private void Open() => owner.Open(link);
    [RelayCommand] private void OpenInBrowser() => owner.OpenInBrowser(link);
    [RelayCommand] private Task Edit() => owner.EditAddress(link);
    [RelayCommand] private void Copy() => owner.CopyAddress(link);
    [RelayCommand] private void Fix() => owner.Fix(link);

    /// <summary>Short names, or whole ones where two would read the same. A site keeps the name it was given in the settings.</summary>
    public static IReadOnlyList<LinkChipViewModel> For(IEnumerable<ListLink> links, string game, ListsViewModel owner) =>
        links.GroupBy(l => l.Found?.Site ?? LinkLabel.Short(l.Label, game), StringComparer.OrdinalIgnoreCase)
            .SelectMany(g => g.Select(l => new LinkChipViewModel(g.Count() == 1 ? g.Key : l.Label, l, owner))).ToList();
}
