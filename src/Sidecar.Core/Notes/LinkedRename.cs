using Sidecar.Core.IO;

namespace Sidecar.Core.Notes;

/// <summary>A card or goal that got another name, with the links to it.</summary>
/// <param name="Now">What it is since. Null when it can't be told.</param>
public sealed record LinkedRename(IReadOnlyList<FileChange> Done, NoteTarget Was, NoteTarget? Now);
