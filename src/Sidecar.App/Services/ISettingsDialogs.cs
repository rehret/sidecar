using Sidecar.App.ViewModels;
using Sidecar.Core.Config;

namespace Sidecar.App.Services;

/// <summary>The forms for a game's settings: its pages, apps and look-up sites. An interface so view models don't touch windows.</summary>
public interface ISettingsDialogs
{
    Task<PageConfig?> EditPage(PageConfig? page, bool adding = false);
    Task<AppConfig?> EditApp(AppConfig? app);
    /// <summary>Asks for a look-up site.</summary>
    Task<LookupConfig?> EditSite(SiteFormViewModel form);
    /// <summary>Shows the look-up sites, to change them there.</summary>
    Task ShowSites(SitesViewModel sites);
}
