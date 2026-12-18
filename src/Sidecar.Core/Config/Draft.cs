namespace Sidecar.Core.Config;

/// <summary>Text typed in home's boxes that hasn't been saved to the journal.</summary>
public sealed record Draft(string Happened, string Next)
{
    public bool IsEmpty => string.IsNullOrWhiteSpace(Happened) && string.IsNullOrWhiteSpace(Next);
}
