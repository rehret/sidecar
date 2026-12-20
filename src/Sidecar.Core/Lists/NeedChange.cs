namespace Sidecar.Core.Lists;

/// <summary>What a need is, or what it should be, all at once.</summary>
/// <param name="UsedUp">It gets used up, rather than kept.</param>
/// <param name="Part">Only for its own goal.</param>
/// <param name="Nice">The goal can be finished without it.</param>
public sealed record NeedChange(string Name, int? Amount, bool UsedUp, bool Part, bool Nice);
