using Sidecar.Core.Lists.Lookups;

namespace Sidecar.App.ViewModels.Messages;

/// <summary>An address should open in the page that links open in.</summary>
public sealed record LinkWanted(OpenedLink Link);
