namespace Sidecar.Core.Extensions;

/// <summary>A version of an extension the store offers, where to download it, and the SHA-256 of the package.</summary>
public sealed record StoreRelease(string Version, string Address, string? Sha256);
