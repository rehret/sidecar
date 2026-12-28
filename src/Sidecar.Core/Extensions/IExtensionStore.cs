namespace Sidecar.Core.Extensions;

/// <summary>Where store extensions are downloaded from.</summary>
public interface IExtensionStore
{
    /// <summary>The store's newest version when it's newer than the one given, or any version when none is given; null when there's nothing newer.</summary>
    Task<StoreRelease?> FindNewerAsync(string id, string? version);

    /// <summary>The package, checked against the store's SHA-256.</summary>
    Task<byte[]> DownloadAsync(StoreRelease release);
}
