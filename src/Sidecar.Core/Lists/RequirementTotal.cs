namespace Sidecar.Core.Lists;

/// <summary>What a goal needs of something, together with the goals it includes. What a finished one needed counts as had.</summary>
public sealed record RequirementTotal(ItemKey Need, int Have, int Total)
{
    public bool Met => Have >= Total;
}
