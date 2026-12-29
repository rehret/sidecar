using Sidecar.App.Services.Dialogs;
using Sidecar.App.ViewModels.Settings;
using Sidecar.Core.Config;
using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Lists.Needs;
using Sidecar.Core.Sharing;

namespace Sidecar.App.Tests;

/// <summary>Answers every kind of dialog from one queue.</summary>
internal sealed class FakeDialogs : IQuestions, IFilePickers, IGoalDialogs, IReferenceDialogs, ISettingsDialogs, IJournalDialogs
{
    public Queue<object?> Answers { get; } = new();
    public Task<string?> AskText(string title, string prompt, string initial = "") => Task.FromResult((string?)Answers.Dequeue());
    public Task<string?> EditText(string title, string prompt, string initial, int lines = 8) => Task.FromResult((string?)Answers.Dequeue());
    public Task<ListLink?> EditLink(string to, ListLink? link = null) => Task.FromResult((ListLink?)Answers.Dequeue());
    public Task<GroupChoice?> GroupGoals(IReadOnlyList<string> groupable, IReadOnlyList<string> goalTitles, string goal) { Groupable = groupable; return Task.FromResult((GroupChoice?)Answers.Dequeue()); }
    public IReadOnlyList<string> Groupable { get; private set; } = [];
    public Task<(string Happened, string Next)?> EditJournal(string happened, string next, string? problem = null)
    {
        Journal.Add((happened, problem));
        return Task.FromResult(((string, string)?)Answers.Dequeue());
    }

    /// <summary>What each journal dialog opened with.</summary>
    public List<(string Happened, string? Problem)> Journal { get; } = [];

    public Task<bool> Confirm(string title, string message, string confirmText) => Task.FromResult((bool)Answers.Dequeue()!);
    public Task<int> Choose(string title, string message, params string[] options) => Task.FromResult((int)Answers.Dequeue()!);
    public Task Inform(string title, string message) { Informed.Add(message); return Task.CompletedTask; }
    /// <summary>What every message said, in order.</summary>
    public List<string> Informed { get; } = [];
    /// <summary>What the last list to pick from held.</summary>
    public IReadOnlyList<string> Pickable { get; private set; } = [];
    public Task<int?> Pick(string title, string message, IReadOnlyList<string> options) { Pickable = options; return Task.FromResult(Answers.Dequeue() is string picked ? options.ToList().IndexOf(picked) : (int?)null); }
    public PageConfig? Offered { get; private set; }
    public Task<PageConfig?> EditPage(PageConfig? page, bool adding = false) { Offered = page; return Task.FromResult((PageConfig?)Answers.Dequeue()); }
    public Task<AppConfig?> EditApp(AppConfig? app) => Task.FromResult((AppConfig?)Answers.Dequeue());
    public Task<string?> PickPicture(string title, bool orProgram = false) => Task.FromResult((string?)Answers.Dequeue());
    /// <summary>What the last reference form opened with.</summary>
    public ReferenceForm? Reference { get; private set; }
    public Task<ReferenceAnswer?> EditReference(ReferenceForm form) { Reference = form; return Task.FromResult((ReferenceAnswer?)Answers.Dequeue()); }
    public Task<IReadOnlyList<string>> PickReferenceFiles(string title, bool several) => Task.FromResult((IReadOnlyList<string>)Answers.Dequeue()!);
    /// <summary>What the last form for starting a goal opened with.</summary>
    public StartForm? Starting { get; private set; }
    public Task<StartAnswer?> StartGoal(StartForm form) { Starting = form; return Task.FromResult((StartAnswer?)Answers.Dequeue()); }
    /// <summary>Fills in the form the way it's typed: a name, an address, and with an ordinary page what it's about.</summary>
    public Task<LookupConfig?> EditSite(SiteFormViewModel form)
    {
        Site = form;
        if (Answers.Dequeue() is not ValueTuple<string, string, string> typed) return Task.FromResult((LookupConfig?)null);
        (form.Name, form.Address, form.About) = typed;
        return Task.FromResult(form.Site);
    }
    public SiteFormViewModel? Site { get; private set; }
    public Task ShowSites(SitesViewModel sites) => Task.CompletedTask;
    /// <summary>The pictures the last clean-up offered.</summary>
    public IReadOnlyList<UnusedPicture>? Unused { get; private set; }
    public Task<ChosenGames?> ChooseGames(string extension, IReadOnlyList<(string Folder, string Name)> games, IReadOnlyList<string>? chosen)
    {
        GamesChosenBefore = chosen;
        return Task.FromResult((ChosenGames?)Answers.Dequeue());
    }

    /// <summary>The games the last extension games dialog opened with ticked.</summary>
    public IReadOnlyList<string>? GamesChosenBefore { get; private set; }
    public Task<bool> ConfirmPictureCleanup(IReadOnlyList<UnusedPicture> pictures, string? game) { Unused = pictures; return Task.FromResult((bool)Answers.Dequeue()!); }
    /// <summary>What the last need form opened with.</summary>
    public RequirementChange? Need { get; private set; }
    public Task<RequirementChange?> EditNeed(RequirementChange need) { Need = need; return Task.FromResult(Answers.Dequeue() is Func<RequirementChange, RequirementChange> edit ? edit(need) : null); }
    public Task<GoalAnswer?> EditGoal(GoalAnswer goal) => Task.FromResult(Answers.Dequeue() switch { string title => goal with { Title = title }, GoalAnswer typed => typed, _ => null });
    public Task<string?> PickFolder(string title) => Task.FromResult((string?)Answers.Dequeue());
    public Task<string?> PickSharedGame(string title) => Task.FromResult((string?)Answers.Dequeue());
    public Task<string?> PickShareDestination(string title, string suggestedName) { SuggestedShareName = suggestedName; return Task.FromResult((string?)Answers.Dequeue()); }
    public string? SuggestedShareName { get; private set; }
    /// <summary>The parts the last checkbox tree offered. The answer is a function picking from them, or null for Cancel.</summary>
    public IReadOnlyList<SharePart>? ShareOffered { get; private set; }
    public Task<IReadOnlyList<ShareItem>?> ChooseShareParts(string title, string message, IReadOnlyList<SharePart> parts, string action)
    {
        ShareOffered = parts;
        return Task.FromResult(Answers.Dequeue() is Func<IReadOnlyList<SharePart>, IReadOnlyList<ShareItem>> choose ? choose(parts) : null);
    }
    /// <summary>The game the target dialog opened with picked.</summary>
    public string? TargetPicked { get; private set; }
    public Task<SharedGameTarget?> ChooseSharedGameTarget(string name, IReadOnlyList<(string Folder, string Name)> games, string? picked)
    {
        TargetPicked = picked;
        return Task.FromResult((SharedGameTarget?)Answers.Dequeue());
    }
}
