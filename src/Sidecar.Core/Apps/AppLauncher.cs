using System.Diagnostics;
using Sidecar.Core.Config;

namespace Sidecar.Core.Apps;

/// <summary>A running process as the launcher sees it. Path is null when Windows won't say (elevated processes).</summary>
public sealed record RunningProcess(string Name, string? Path);

public interface IProcessHost
{
    IEnumerable<RunningProcess> Running();
    void Start(ProcessStartInfo info);
}

/// <summary>Launches a game's apps. Sidecar never closes them.</summary>
public sealed class AppLauncher(IProcessHost host)
{
    public static AppLauncher ForThisMachine() => new(new SystemProcessHost());

    /// <summary>
    /// True when a process runs from the app's path. When a process's path can't be read, a matching
    /// file name counts, so an elevated copy isn't launched twice.
    /// </summary>
    public bool IsRunning(AppConfig app)
    {
        var target = FullPath(app.Path);
        if (target is null) return false;
        var name = System.IO.Path.GetFileNameWithoutExtension(target);
        return host.Running().Any(p => p.Path is not null
            ? string.Equals(FullPath(p.Path), target, StringComparison.OrdinalIgnoreCase)
            : string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    public void Launch(AppConfig app)
    {
        var path = Environment.ExpandEnvironmentVariables(app.Path);
        var isExe = string.Equals(System.IO.Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase);
        // Executables start directly with their own folder as working directory, which many apps expect.
        // Anything else (a shortcut, a document) goes through the shell so Windows picks the program.
        var info = new ProcessStartInfo(path) { UseShellExecute = !isExe };
        if (isExe) info.WorkingDirectory = System.IO.Path.GetDirectoryName(path) ?? "";
        foreach (var arg in app.Args) info.ArgumentList.Add(arg);
        host.Start(info);
    }

    /// <summary>Launches each autostart app that isn't running yet; returns the apps it launched.</summary>
    public IReadOnlyList<AppConfig> LaunchAutostart(GameConfig game, Action<AppConfig, Exception>? onError = null) =>
        LaunchMissing(game.Apps.Where(a => a.Autostart), onError);

    /// <summary>Launches each app that isn't running yet; returns the apps it launched.</summary>
    public IReadOnlyList<AppConfig> LaunchMissing(IEnumerable<AppConfig> apps, Action<AppConfig, Exception>? onError = null)
    {
        var launched = new List<AppConfig>();
        foreach (var app in apps.Where(a => !string.IsNullOrWhiteSpace(a.Path)))
        {
            if (IsRunning(app)) continue;
            try { Launch(app); launched.Add(app); }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
            {
                onError?.Invoke(app, e);
            }
        }
        return launched;
    }

    private static string? FullPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try { return System.IO.Path.GetFullPath(Environment.ExpandEnvironmentVariables(path)); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }
}

public sealed class SystemProcessHost : IProcessHost
{
    public IEnumerable<RunningProcess> Running()
    {
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                string? path = null;
                try { path = p.MainModule?.FileName; }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException) { }
                yield return new RunningProcess(p.ProcessName, path);
            }
        }
    }

    public void Start(ProcessStartInfo info) => Process.Start(info)?.Dispose();
}
