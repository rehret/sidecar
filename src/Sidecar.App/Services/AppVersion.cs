using System.Reflection;

namespace Sidecar.App.Services;

/// <summary>Which build this is.</summary>
public static class AppVersion
{
    public static string Text { get; } = Shown(typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);

    /// <summary>"1.2.0 (9f23522)" for "1.2.0+" and a whole commit id.</summary>
    public static string Shown(string? version) => version?.Split('+', 2) switch
    {
        [var number, { Length: >= 7 } commit] => $"{number} ({commit[..7]})",
        [var number, ..] => number,
        null => "unknown",
    };
}
