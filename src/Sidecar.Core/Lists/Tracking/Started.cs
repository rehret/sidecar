using Sidecar.Core.IO;

namespace Sidecar.Core.Lists.Tracking;

/// <summary>The files starting goals changed.</summary>
public sealed record Started(IReadOnlyList<FileChange> Changes);
