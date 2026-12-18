using System.Globalization;

namespace Sidecar.App.ViewModels;

/// <summary>Days in words.</summary>
internal static class When
{
    /// <summary>"today", "Wednesday" within the last week, else "November 13".</summary>
    public static string Day(DateOnly day, DateOnly today) => (today.DayNumber - day.DayNumber) switch
    {
        0 => "today",
        1 => "yesterday",
        > 1 and < 7 => day.ToString("dddd", CultureInfo.CurrentCulture),
        _ => day.ToString(day.Year == today.Year ? "MMMM d" : "MMMM d, yyyy", CultureInfo.CurrentCulture),
    };

    /// <summary>The day, and how long ago that is.</summary>
    public static string Ago(DateOnly day, DateOnly today)
    {
        var days = today.DayNumber - day.DayNumber;
        return Day(day, today) + days switch
        {
            < 2 => "",
            < 14 => $", {days} days ago",
            < 60 => $", {days / 7} weeks ago",
            < 730 => $", {days / 30} months ago",
            _ => $", {days / 365} years ago",
        };
    }
}
