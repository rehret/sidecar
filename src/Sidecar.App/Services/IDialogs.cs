using Sidecar.App.ViewModels;
using Sidecar.Core.Config;
using Sidecar.Core.Lists;

namespace Sidecar.App.Services;

/// <summary>The questions view models ask the user. An interface so view models don't touch windows.</summary>
public interface IDialogs
{
    Task<string?> AskText(string title, string prompt, string initial = "");
    /// <summary>Like AskText, but an empty answer is an answer; null means it was cancelled.</summary>
    Task<string?> EditText(string title, string prompt, string initial, int lines = 8);
    Task<bool> Confirm(string title, string message, string confirmText);
    /// <summary>Returns the index of the chosen option, or -1 when the dialog is closed.</summary>
    Task<int> Choose(string title, string message, params string[] options);
    Task Inform(string title, string message);
    /// <summary>Has one picked from a list that can be long. Null when the dialog is closed.</summary>
    Task<int?> Pick(string title, string message, IReadOnlyList<string> options);
    Task<PageConfig?> EditPage(PageConfig? page, bool adding = false);
    Task<AppConfig?> EditApp(AppConfig? app);
    /// <summary>Asks for a link: a new one, or changes to the one given.</summary>
    Task<ListLink?> EditLink(string to, ListLink? link = null);
    /// <summary>Asks which goals become needs of one goal.</summary>
    /// <param name="groupable">The goals that can be ticked.</param>
    /// <param name="goalTitles">Every goal in the list, suggested as the goal to group under.</param>
    /// <param name="goal">The goal to group under, as first filled in.</param>
    Task<GroupChoice?> GroupGoals(IReadOnlyList<string> groupable, IReadOnlyList<string> goalTitles, string goal);
    /// <summary>Asks for changes to a journal entry, saying why the last try failed, if it did.</summary>
    Task<(string Happened, string Next)?> EditJournal(string happened, string next, string? problem = null);
    Task<string?> PickFolder(string title);
    Task<string?> PickPicture(string title, bool orProgram = false);
    /// <summary>Asks for a reference item's title, group and source, and what it becomes when there's a choice.</summary>
    Task<ReferenceAnswer?> EditReference(ReferenceForm form);
    /// <summary>Asks what to call a goal, how to look it up and which list it goes in.</summary>
    Task<StartAnswer?> StartGoal(StartForm form);
    /// <summary>Asks what a need should be.</summary>
    Task<RequirementChange?> EditNeed(RequirementChange need);
    /// <summary>Asks for a goal's title and the name it's looked up by.</summary>
    Task<GoalAnswer?> EditGoal(GoalAnswer goal);
    /// <summary>Asks for a look-up site.</summary>
    Task<LookupConfig?> EditSite(SiteFormViewModel form);
    /// <summary>Shows the look-up sites, to change them there.</summary>
    Task ShowSites(SitesViewModel sites);
    /// <summary>Asks for pictures, tables or texts.</summary>
    Task<IReadOnlyList<string>> PickReferenceFiles(string title, bool several);
}
