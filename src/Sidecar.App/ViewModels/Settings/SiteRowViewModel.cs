using Sidecar.Core.Config;

namespace Sidecar.App.ViewModels.Settings;

/// <summary>A look-up site in a list of them.</summary>
public sealed class SiteRowViewModel(LookupConfig site)
{
    public LookupConfig Site => site;
    public string Name => site.Name.Length > 0 ? site.Name : "No name";
    public string Address => site.Url;
    /// <summary>It has a mistake in it, so there are no links to it.</summary>
    public bool IsBroken => !LookupConfig.IsUsable(site.Url);
}
