namespace Sidecar.Core.Config;

/// <summary>The two latest sessions of a playthrough, and what's typed on its home but not saved yet. State, kept in window.json.</summary>
public sealed record PlayRecord(PlaySession? Current = null, PlaySession? Previous = null)
{
    /// <summary>Typed about the last session, and about this one.</summary>
    public Draft? LastDraft { get; init; }
    public Draft? NowDraft { get; init; }

    /// <summary>The session going on, if any.</summary>
    public PlaySession? Now(DateTime now) => Current?.IsOn(now) == true ? Current : null;

    /// <summary>The latest session that's over.</summary>
    public PlaySession? Last(DateTime now) => Current?.IsOn(now) == true ? Previous : Current;

    /// <summary>Notes that something was done now: the session goes on, or a new one starts.</summary>
    public PlayRecord Active(DateTime now, string? pageTitle = null, string? pageUrl = null, string? pageHome = null)
    {
        var record = Now(now) is { } on ? this with { Current = on with { End = now > on.End ? now : on.End } }
            : this with { Current = new PlaySession(now, now), Previous = Current };
        return pageUrl is null ? record : record with { Current = record.Current! with { PageTitle = pageTitle, PageUrl = pageUrl, PageHome = pageHome } };
    }
}
