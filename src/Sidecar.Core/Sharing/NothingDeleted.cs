using Sidecar.Core.Notes;

namespace Sidecar.Core.Sharing;

/// <summary>Sharing and merging only read and add; the files they go through still ask for a recycle bin.</summary>
internal sealed class NothingDeleted : IRecycleBin
{
    public static readonly NothingDeleted Instance = new();
    public void Delete(string path) => throw new InvalidOperationException("Sharing deletes nothing.");
    public void DeleteFolder(string path) => throw new InvalidOperationException("Sharing deletes nothing.");
}
