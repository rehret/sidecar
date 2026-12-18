using Sidecar.Core.Lists;

namespace Sidecar.App.ViewModels;

/// <summary>What "Still needed" is narrowed to: one entry, or everything.</summary>
public sealed record FocusChoice(EntryId? Id, string Label);
