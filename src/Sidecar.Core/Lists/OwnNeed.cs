namespace Sidecar.Core.Lists;

/// <summary>What one goal needs of something, with a name written twice counted together.</summary>
public sealed record OwnNeed(NeedRef Need, int Count, bool UsedUp, bool Nice)
{
    public string Name => Need.Name;
}
