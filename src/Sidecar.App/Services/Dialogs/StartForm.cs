using Sidecar.Core.Lists;

namespace Sidecar.App.Services.Dialogs;

/// <summary>What the form for starting a goal opens with.</summary>
/// <param name="Lists">The lists it can go in. A new one can be made too.</param>
/// <param name="AsksLookup">Whether names are looked up in this game.</param>
public sealed record StartForm(string Title, string Lookup, IReadOnlyList<GoalListDefinition> Lists, bool AsksLookup);
