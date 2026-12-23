using Sidecar.Core.Lists;

namespace Sidecar.App.ViewModels.Messages;

/// <summary>A goal should be started: worked on now.</summary>
public sealed record GoalStartWanted(GoalListDefinition List, string Title);
