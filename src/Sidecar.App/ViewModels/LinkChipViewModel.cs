using CommunityToolkit.Mvvm.Input;
using Sidecar.Core.Lists;

namespace Sidecar.App.ViewModels;

/// <summary>A link on home, under a short name.</summary>
public sealed partial class LinkChipViewModel(string name, ListLink link, Action<ListLink> open)
{
    /// <summary>Everything that makes this link differ from another.</summary>
    public object Shows => (name, link);
    public string Name => name;
    public string Tip => link.Title is null ? link.Url : $"{link.Title}\n{link.Url}";
    [RelayCommand] private void Open() => open(link);

    /// <summary>Short names, or whole ones where two would read the same.</summary>
    public static IReadOnlyList<LinkChipViewModel> For(IEnumerable<ListLink> links, string game, Action<ListLink> open) =>
        links.GroupBy(l => LinkLabel.Short(l.Label, game), StringComparer.OrdinalIgnoreCase)
            .SelectMany(g => g.Select(l => new LinkChipViewModel(g.Count() == 1 ? g.Key : l.Label, l, open))).ToList();
}
