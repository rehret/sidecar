using Sidecar.Core.IO;

namespace Sidecar.Core.Lists;

/// <summary>What starting goals did to the rest of their lists.</summary>
/// <param name="Along">How many others were being worked on already, going by their stage. Only the first time in a list.</param>
/// <param name="Later">How many went to Later.</param>
public sealed record Started(int Along, int Later, IReadOnlyList<FileChange> Changes);
