using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Search;

namespace Sidecar.App.ViewModels.Search;

/// <summary>Searches everything in every game, the one that's open first. Everything is read once, when the search opens.</summary>
public sealed partial class SearchViewModel : ObservableObject
{
    private const int MostHere = 30, MostElsewhere = 15;

    private readonly string? current;
    private readonly Dictionary<string, string> names;
    private readonly Action<SearchItem> open;
    private readonly Func<string, IReadOnlyList<ListLink>> sites;
    private SearchIndex? index;

    /// <param name="current">The folder of the game that's open.</param>
    /// <param name="sites">Where a name leads at each site the open game looks names up at.</param>
    public SearchViewModel(IReadOnlyList<SearchGame> games, string? current, Func<string, IReadOnlyList<ListLink>> sites, Action<SearchItem> open)
    {
        this.sites = sites;
        this.current = current;
        this.open = open;
        names = games.ToDictionary(g => g.Game.FolderName, g => g.Game.DisplayName, StringComparer.OrdinalIgnoreCase);
        Reading = Read(games);
    }

    public ObservableCollection<SearchRowViewModel> Rows { get; } = [];
    [ObservableProperty] private string? query = "";
    [ObservableProperty] private SearchRowViewModel? highlighted;
    public bool HasRows => Rows.Count > 0;
    public string? Hint => index is null ? "Reading your games..."
        : string.IsNullOrWhiteSpace(Query) ? "Reference material, notes, lists, pages and the journal, in every game."
        : Rows.All(r => r.Item.Kind == SearchKind.Site) ? "Nothing in Sidecar has all of those words." : null;

    public Task Reading { get; }

    private async Task Read(IReadOnlyList<SearchGame> games)
    {
        index = await Task.Run(() => SearchIndex.Of(games));
        Refresh();
    }

    partial void OnQueryChanged(string? value) => Refresh();

    private void Refresh()
    {
        Rows.Clear();
        var words = Query ?? "";
        if (index is not null)
            foreach (var game in index.Find(words, i => i.Game == current, MostHere).Concat(index.Find(words, i => i.Game != current, MostElsewhere)).GroupBy(i => i.Game))
                foreach (var (item, i) in game.Select((item, i) => (item, i))) Rows.Add(new SearchRowViewModel(item, i == 0 ? names[game.Key] : null, words));
        // Last, so Enter still opens what's in Sidecar when there's anything.
        if (index is not null && current is not null && words.Trim() is { Length: > 0 } name)
            foreach (var (link, i) in sites(name).Select((link, i) => (link, i)))
                Rows.Add(new SearchRowViewModel(new SearchItem(current, SearchKind.Site, $"Look up \"{name}\" on {link.Title}", name, "") { Url = link.Url }, i == 0 ? "On the web" : null, words));
        Highlighted = Rows.FirstOrDefault();
        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(Hint));
    }

    public void MoveHighlight(int by)
    {
        if (Rows.Count == 0) return;
        Highlighted = Rows[Math.Clamp((Highlighted is null ? -1 : Rows.IndexOf(Highlighted)) + by, 0, Rows.Count - 1)];
    }

    /// <summary>Opens the highlighted row; false when there's none.</summary>
    public bool Open()
    {
        if (Highlighted is not { } row) return false;
        open(row.Item);
        return true;
    }
}
