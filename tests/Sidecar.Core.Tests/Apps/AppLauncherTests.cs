using System.Diagnostics;
using Sidecar.Core.Apps;
using Sidecar.Core.Config;
using Sidecar.Core.Lists.Tracking;

namespace Sidecar.Core.Tests.Apps;

public class AppLauncherTests
{
    private sealed class FakeHost(params RunningProcess[] running) : IProcessHost
    {
        public List<ProcessStartInfo> Started { get; } = [];
        public IEnumerable<RunningProcess> Running() => running;
        public void Start(ProcessStartInfo info) => Started.Add(info);
    }

    private static AppConfig App(string path, bool autostart = true, params string[] args) =>
        new() { Name = Path.GetFileName(path), Path = path, Autostart = autostart, Args = [.. args] };

    [Fact]
    public void Autostart_skips_running_apps_and_non_autostart_apps()
    {
        var host = new FakeHost(new RunningProcess("Discord", @"C:\Apps\Discord.exe"));
        var game = new GameConfig { Apps = [App(@"C:\Apps\discord.EXE"), App(@"C:\Apps\Timer.exe"), App(@"C:\Apps\Manual.exe", autostart: false)] };

        var launched = new AppLauncher(host).LaunchAutostart(game);

        Assert.Equal([@"C:\Apps\Timer.exe"], launched.Select(a => a.Path));
        var info = Assert.Single(host.Started);
        Assert.False(info.UseShellExecute);
        Assert.Equal(@"C:\Apps", info.WorkingDirectory);
    }

    [Fact]
    public void A_process_without_a_readable_path_matches_by_name()
    {
        var host = new FakeHost(new RunningProcess("Timer", null));
        Assert.True(new AppLauncher(host).IsRunning(App(@"C:\Apps\Timer.exe")));
    }

    [Fact]
    public void Arguments_pass_through_one_by_one_and_shortcuts_use_the_shell()
    {
        var host = new FakeHost();
        var launcher = new AppLauncher(host);
        launcher.Launch(App(@"C:\Apps\Tool.exe", true, "--mode", "two words"));
        launcher.Launch(App(@"C:\Links\Tool.lnk"));
        Assert.Equal(["--mode", "two words"], host.Started[0].ArgumentList);
        Assert.True(host.Started[1].UseShellExecute);
    }

    [Fact]
    public void Launch_failures_are_reported_and_the_rest_still_launch()
    {
        var host = new ThrowingHost();
        var errors = new List<string>();
        var game = new GameConfig { Apps = [App(@"C:\Bad.exe"), App(@"C:\Good.exe")] };
        var launched = new AppLauncher(host).LaunchAutostart(game, (a, _) => errors.Add(a.Path));
        Assert.Equal([@"C:\Bad.exe"], errors);
        Assert.Equal([@"C:\Good.exe"], launched.Select(a => a.Path));
    }

    private sealed class ThrowingHost : IProcessHost
    {
        public IEnumerable<RunningProcess> Running() => [];
        public void Start(ProcessStartInfo info)
        {
            if (info.FileName.Contains("Bad")) throw new System.ComponentModel.Win32Exception(2);
        }
    }
}
