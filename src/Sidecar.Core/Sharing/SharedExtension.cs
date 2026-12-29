namespace Sidecar.Core.Sharing;

/// <summary>A store extension a shared game uses. Only its id travels; the extension itself comes from the store.</summary>
public sealed record SharedExtension(string Id, string Name);
