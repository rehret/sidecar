namespace Sidecar.Core.Reference;

/// <summary>What one change did to one file. Null is no file.</summary>
public sealed record FileChange(string Path, byte[]? Before, byte[]? After);
