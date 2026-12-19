using Sidecar.Core.Config;

namespace Sidecar.Core.Search;

/// <summary>A game to search, in the playthrough that's in use.</summary>
public sealed record SearchGame(GameEntry Game, string Playthrough);
