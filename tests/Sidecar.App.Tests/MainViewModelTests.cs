using System.ComponentModel;
using System.Diagnostics;
using Sidecar.App.ViewModels;
using Sidecar.Core.Apps;
using Sidecar.Core.Config;

namespace Sidecar.App.Tests;

public sealed class MainViewModelTests : IDisposable
{
    private sealed class FakeHost : IProcessHost
    {
        public bool Fails { get; set; }
        public IEnumerable<RunningProcess> Running() => [];
        public void Start(ProcessStartInfo info) { if (Fails) throw new Win32Exception("no such file"); }
    }

    private readonly string folder = Directory.CreateTempSubdirectory("sidecar-main").FullName;

    [Fact]
    public void Starting_an_app_takes_down_its_earlier_error_but_no_other_message()
    {
        var game = Directory.CreateDirectory(Path.Combine(folder, "games", "g")).FullName;
        File.WriteAllText(Path.Combine(game, "game.yaml"), "name: G\napps:\n  - name: Map\n    path: C:\\map.exe\n");
        var store = new SettingsStore(Path.Combine(folder, "settings.yaml"));
        store.SaveConfigFolder(folder);
        var host = new FakeHost { Fails = true };
        var main = new MainViewModel(store, new AppLauncher(host));
        main.Reload(selectFolder: "g");
        var app = Assert.Single(main.Apps);

        app.LaunchCommand.Execute(null);
        Assert.Contains("Couldn't start Map", main.StatusMessage);
        host.Fails = false;
        app.LaunchCommand.Execute(null);
        Assert.Null(main.StatusMessage);
        Assert.True(app.JustStarted);

        main.StatusMessage = "Couldn't save the note";
        app.LaunchCommand.Execute(null);
        Assert.Equal("Couldn't save the note", main.StatusMessage);
        main.Notes.Dispose();
    }

    public void Dispose() => Directory.Delete(folder, recursive: true);
}
