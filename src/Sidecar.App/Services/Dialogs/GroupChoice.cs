using Sidecar.Core.Lists.Goals;

namespace Sidecar.App.Services.Dialogs;

/// <summary>Which entries become needs, and of what.</summary>
public sealed record GroupChoice(IReadOnlyList<string> Titles, string Goal);
