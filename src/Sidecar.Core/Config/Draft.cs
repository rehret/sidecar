namespace Sidecar.Core.Config;

/// <summary>Text typed in home's boxes that hasn't been saved to the journal.</summary>
/// <param name="Day">The day it's about.</param>
public sealed record Draft(string Happened, string Next, DateOnly? Day = null)
{
    public bool IsEmpty => string.IsNullOrWhiteSpace(Happened) && string.IsNullOrWhiteSpace(Next);
}
