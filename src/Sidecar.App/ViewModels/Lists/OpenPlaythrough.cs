using Sidecar.App.Services;
using Sidecar.Core.Config;
using Sidecar.Core.IO;
using Sidecar.Core.Lists;
using Sidecar.Core.Lists.Tracking;
using Sidecar.Core.Notes;
using Sidecar.Core.Reference;

namespace Sidecar.App.ViewModels.Lists;

/// <summary>The game and playthrough open on the Lists screen.</summary>
public sealed record OpenPlaythrough(ReadableGame Game, PlaythroughFolder Folder)
{
    /// <summary>The playthrough, for the record of when it was played.</summary>
    public string Key => PlaySessions.BuildKey(Game.FolderName, Folder.Folder);

    /// <summary>The playthrough's own folder.</summary>
    public string FolderPath => ListFiles.PlaythroughPath(Game.FolderPath, Folder.Folder);

    public Playthrough LoadPlaythrough(IReadOnlyList<ReferenceItem> cards) =>
        new(ListFiles.Lists(Game.FolderPath, Folder.Folder), ListFiles.LoadProgress(Game.FolderPath, Folder.Folder), cards);

    public ListEditor CreateListEditor(IRecycleBin recycleBin, DateOnly today) => new(Game.FolderPath, Folder.Folder, recycleBin, today);

    public ProgressEditor CreateProgressEditor(DateOnly today) => new(Game.FolderPath, Folder.Folder, today);

    public CardEditor CreateCardEditor(IRecycleBin recycleBin, DateOnly today) => new(Game.FolderPath, Folder.Folder, recycleBin, today);

    public NoteLinkEditor CreateNoteLinkEditor(IRecycleBin recycleBin) => new(Game.FolderPath, Folder.Folder, recycleBin);
}
