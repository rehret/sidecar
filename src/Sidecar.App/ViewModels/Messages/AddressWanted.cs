namespace Sidecar.App.ViewModels.Messages;

/// <summary>An address should open in the game's page it was reached from, if that's still there, else where links open.</summary>
/// <param name="Home">That page's own address.</param>
public sealed record AddressWanted(string? Title, string Address, string? Home);
