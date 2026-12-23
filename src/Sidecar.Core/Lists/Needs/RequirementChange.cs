namespace Sidecar.Core.Lists.Needs;

/// <summary>What a need is, or what it should be, all at once.</summary>
/// <param name="UsedUp">It gets used up, rather than kept.</param>
/// <param name="Part">Only for its own goal.</param>
/// <param name="Nice">The goal can be finished without it.</param>
public sealed record RequirementChange(string Name, int? Amount, bool Consumed, bool GoalSpecific, bool Optional);
