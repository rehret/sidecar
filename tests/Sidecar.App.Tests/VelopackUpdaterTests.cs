using Sidecar.App.Services;

namespace Sidecar.App.Tests;

public sealed class VelopackUpdaterTests
{
    [Fact]
    public void Restarting_keeps_the_options_but_not_the_game_to_open()
    {
        string[] args = ["--settings", @"D:\other\settings.yaml", "--GAME", "warframe"];

        Assert.Equal(["--settings", @"D:\other\settings.yaml"], VelopackUpdater.RestartArguments(args));
    }

    [Fact]
    public void A_copy_Velopack_never_started_isnt_installed()
    {
        Assert.False(new VelopackUpdater().IsInstalled);
    }
}
