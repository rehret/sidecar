using Sidecar.App.ViewModels.Lists;
using Sidecar.Core.Config;
using Sidecar.Core.Lists;
using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Lists.Lookups;
using Sidecar.Core.Lists.Tracking;
using Sidecar.Core.Notes;
using Sidecar.Core.Reference;

namespace Sidecar.App.ViewModels;

/// <summary>
/// What the window has open: the game, its playthrough, and what was read from them last. The lists screen reads
/// them and shows them here; every other screen reads them from here.
/// </summary>
public sealed class NowPlaying
{
    public static Playthrough Empty => new([], new Progress("", new Dictionary<string, int>(), [], []));

    public ReadableGame? Game { get; private set; }

    /// <summary>The game's playthroughs.</summary>
    public IReadOnlyList<PlaythroughFolder> Playthroughs { get; private set; } = [];

    /// <summary>The playthrough in use.</summary>
    public PlaythroughFolder? Folder { get; private set; }

    /// <summary>The open game and playthrough, when both are chosen.</summary>
    public OpenPlaythrough? Open => Game is null || Folder is null ? null : new(Game, Folder);

    /// <summary>The playthrough in use, for the record of when it was played.</summary>
    public string? Key => Open?.Key;

    public bool HasSeveral => Playthroughs.Count > 1;

    /// <summary>The playthrough in use as it was read last.</summary>
    public Playthrough Playthrough { get; private set; } = Empty;

    /// <summary>The game's reference material, which goals can be connected to.</summary>
    public IReadOnlyList<ReferenceItem> Cards { get; private set; } = [];

    /// <summary>What's known about finding pages by name.</summary>
    public LookUps Look { get; private set; } = new([], []);

    /// <summary>How the game's notes are linked.</summary>
    public NoteMap Map { get; private set; } = NoteMap.Empty;

    /// <summary>Everything was read again.</summary>
    public event Action? Reloaded;

    /// <summary>Takes what the lists screen read. It tells the others with <see cref="ReportReloaded"/>, once it shows it itself.</summary>
    public void Show(ReadableGame? game, IReadOnlyList<PlaythroughFolder> playthroughs, PlaythroughFolder? folder, Playthrough playthrough, IReadOnlyList<ReferenceItem> cards, LookUps look, NoteMap map) =>
        (Game, Playthroughs, Folder, Playthrough, Cards, Look, Map) = (game, playthroughs.ToList(), folder, playthrough, cards, look, map);

    public void ReportReloaded() => Reloaded?.Invoke();

    /// <summary>The card a goal is connected to, if it's there.</summary>
    public ReferenceItem? FindCardOf(GoalDefinition entry) => FindCardWith(entry.Card);

    public ReferenceItem? FindCardWith(string? id) => id is null ? null : Cards.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>What a note can link to. A goal that's called the same as its card is there once.</summary>
    public IReadOnlyList<LinkChoice> FindLinkChoices() =>
        Map.Targets.All.Select(t => (Target: t, Text: Map.Targets.TextFor(t))).Where(t => Map.Targets.Resolve(t.Text)?.Target == t.Target)   // of two with one name, only the first can be meant
            .Select(t => t.Target.Kind == NoteTargetKind.Note ? new LinkChoice(t.Target.Name, t.Text, "note", Map.Note(t.Target.Where)?.Headings.Select(h => h.Text).ToList())
                : new LinkChoice(t.Target.Name, t.Text, t.Target.Kind == NoteTargetKind.Card ? "card" : "goal", null) { Hidden = IsCalledLikeItsCard(t.Target) })
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

    private bool IsCalledLikeItsCard(NoteTarget target) => target.Kind == NoteTargetKind.Goal
        && FindList(target.Where)?.FindGoal(target.Name) is { } goal && FindCardOf(goal.Definition) is { } card && Names.Same(card.Name, target.Name);

    private GoalList? FindList(string file) => Playthrough.Lists.FirstOrDefault(l => string.Equals(l.Definition.File, file, StringComparison.OrdinalIgnoreCase));
}
