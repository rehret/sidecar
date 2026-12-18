using System.Text.Json.Serialization;

namespace Sidecar.Core.Config;

/// <summary>A stretch of using Sidecar with one playthrough, in local time. It belongs to the day it started.</summary>
/// <param name="Written">Whether a journal entry was saved about it.</param>
/// <param name="PageUrl">Where the page opened last had got to.</param>
/// <param name="PageHome">That page's own address, which tells which of the game's pages it was.</param>
public sealed record PlaySession(DateTime Start, DateTime End, bool Written = false, string? PageTitle = null, string? PageUrl = null, string? PageHome = null)
{
    /// <summary>A pause this long ends a session.</summary>
    public static readonly TimeSpan Gap = TimeSpan.FromHours(4);

    [JsonIgnore] public DateOnly Day => DateOnly.FromDateTime(Start);

    /// <summary>Still going. A clock set back counts as going too, rather than ending every session.</summary>
    public bool IsOn(DateTime now) => now - End < Gap;
}
