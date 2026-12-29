using Sidecar.App.ViewModels.Settings;
using Sidecar.Core.Config;
using Sidecar.Core.Sharing;

namespace Sidecar.App.Services.Dialogs;

/// <summary>The forms for a game's settings: its pages, apps and look-up sites. An interface so view models don't touch windows.</summary>
public interface ISettingsDialogs
{
    Task<PageConfig?> EditPage(PageConfig? page, bool adding = false);
    Task<AppConfig?> EditApp(AppConfig? app);
    /// <summary>Asks for a look-up site.</summary>
    Task<LookupConfig?> EditSite(SiteFormViewModel form);
    /// <summary>Shows the look-up sites, to change them there.</summary>
    Task ShowSites(SitesViewModel sites);
    /// <summary>Shows the pictures nothing uses, and asks whether to send them to the Recycle Bin.</summary>
    /// <param name="game">The one game they're from, or null when they're from every game.</param>
    /// <summary>Which games an extension runs in: every game, or those ticked. Null when it was closed.</summary>
    Task<ChosenGames?> ChooseGames(string extension, IReadOnlyList<(string Folder, string Name)> games, IReadOnlyList<string>? chosen);

    /// <summary>The checkbox tree for sharing a game or bringing one in. Null when it was closed.</summary>
    /// <param name="action">The accepting button's text.</param>
    Task<IReadOnlyList<ShareItem>?> ChooseShareParts(string title, string message, IReadOnlyList<SharePart> parts, string action);

    /// <summary>Which game a shared game goes into: one of the person's, or a new one. Null when it was closed.</summary>
    /// <param name="picked">The folder picked to start with; null picks a new game.</param>
    Task<SharedGameTarget?> ChooseSharedGameTarget(string name, IReadOnlyList<(string Folder, string Name)> games, string? picked);

    Task<bool> ConfirmPictureCleanup(IReadOnlyList<UnusedPicture> pictures, string? game);
}
