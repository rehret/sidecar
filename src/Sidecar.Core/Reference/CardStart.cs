using Sidecar.Core.IO;
using Sidecar.Core.Lists.Tracking;

namespace Sidecar.Core.Reference;

/// <summary>A goal that was started for a card.</summary>
/// <param name="Title">The title it got, which differs from the one asked for when that was taken.</param>
public sealed record CardStart(string ListFile, string Title, Started Started, IReadOnlyList<FileChange> Changes);
