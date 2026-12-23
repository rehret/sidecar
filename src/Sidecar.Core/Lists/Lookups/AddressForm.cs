namespace Sidecar.Core.Lists.Lookups;

/// <summary>What an address tells about how its site writes names.</summary>
/// <param name="Url">The address with the name's place open. Null when the name isn't in it.</param>
/// <param name="IsUnclear">The name is there, but it's one word, which doesn't show how longer ones are joined.</param>
public sealed record AddressForm(string? Url, bool IsUnclear);
