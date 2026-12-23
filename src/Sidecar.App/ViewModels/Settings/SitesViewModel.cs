using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.App.Controls;
using Sidecar.App.Services.Dialogs;
using Sidecar.Core.Config;
using Sidecar.Core.Lists.Lookups;

namespace Sidecar.App.ViewModels.Settings;

/// <summary>The sites a game's names are looked up at, for the settings and the window a list opens.</summary>
/// <param name="read">The sites as the game's file has them now.</param>
/// <param name="change">Sets the sites: the ones that were read, what they should be, and for each its place among those, or null for a new one. False when it didn't work.</param>
/// <param name="sample">A name from the game's lists, to show where a site leads.</param>
/// <param name="offered">An address that the game's links have in common, to start with.</param>
public sealed partial class SitesViewModel(Func<IReadOnlyList<LookupConfig>> read, Func<IReadOnlyList<LookupConfig>, IReadOnlyList<LookupConfig>, IReadOnlyList<int?>, bool> change, Func<string> sample, Func<string?> offered, Func<IQuestions?> questions, Func<ISettingsDialogs?> settingsDialogs) : ObservableObject
{
    public ObservableCollection<SiteRowViewModel> Rows { get; } = [];
    public bool IsEmpty => Rows.Count == 0;
    [ObservableProperty] private SiteRowViewModel? selected;

    private IReadOnlyList<LookupConfig> shown = [];   // what the rows were made from

    public void Refresh()
    {
        var at = Selected is null ? -1 : Rows.IndexOf(Selected);
        Rows.Clear();
        foreach (var site in LookupSites.Usable(shown = read())) Rows.Add(new SiteRowViewModel(site));
        Selected = at < 0 ? null : Rows.ElementAtOrDefault(Math.Min(at, Rows.Count - 1));
        OnPropertyChanged(nameof(IsEmpty));
    }

    private bool Apply(List<(LookupConfig Site, int? Was)> wanted)
    {
        var worked = change(shown, wanted.Select(s => s.Site).ToList(), wanted.Select(s => s.Was).ToList());
        Refresh();
        return worked;
    }

    private List<(LookupConfig Site, int? Was)> Now => Rows.Select((r, i) => (r.Site, (int?)i)).ToList();
    private List<LookupConfig> Except(SiteRowViewModel? row) => Rows.Where(r => r != row).Select(r => r.Site).ToList();

    [RelayCommand]
    private async Task Add()
    {
        if (settingsDialogs() is not { } ask) return;
        var form = new SiteFormViewModel(null, Except(null), sample()) { Address = Rows.Count == 0 ? offered() ?? "" : "" };
        if (await ask.EditSite(form) is { } site && Apply([.. Now, (site, null)])) Selected = Rows.LastOrDefault();
    }

    [RelayCommand]
    private async Task Edit(SiteRowViewModel? row)
    {
        if ((row ?? Selected) is not { } current || settingsDialogs() is not { } ask) return;
        Selected = current;
        if (await ask.EditSite(new SiteFormViewModel(current.Site, Except(current), sample())) is not { } site) return;
        Apply(Now.Select(s => ReferenceEquals(s.Site, current.Site) ? (site, s.Was) : s).ToList());
    }

    [RelayCommand]
    private async Task Remove(SiteRowViewModel? row)
    {
        if ((row ?? Selected) is not { } current || questions() is not { } ask) return;
        Selected = current;
        if (await ask.Confirm("Remove site", $"Remove {current.Name}? Goals and needs lose their links to it. Pages you picked by hand for it come back if you add it again.", "Remove"))
            Apply(Now.Where(s => !ReferenceEquals(s.Site, current.Site)).ToList());
    }

    [RelayCommand]
    private void Reorder(Reorder move)
    {
        var all = Now;
        var moved = all[move.From];
        all.RemoveAt(move.From);
        all.Insert(move.To, moved);
        if (Apply(all)) Selected = Rows[move.To];
    }

    /// <summary>Moves the selected site up or down.</summary>
    public void Move(int by)
    {
        if (Selected is { } row && Rows.IndexOf(row) is var from && from + by is var to && to >= 0 && to < Rows.Count) Reorder(new Reorder(row, from, to));
    }
}
