using Sidecar.Core.Config;
using Sidecar.Core.Extensions;

namespace Sidecar.Core.Tests.Extensions;

public sealed class ExtensionConfigTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("sidecar-settings-").FullName;

    public void Dispose() => Directory.Delete(folder, true);

    [Theory]
    [InlineData(false, null, "destiny-2", true)]
    [InlineData(false, null, null, true)]
    [InlineData(false, "Destiny-2", "destiny-2", true)]
    [InlineData(false, "warframe", "destiny-2", false)]
    [InlineData(false, "destiny-2", null, false)]
    [InlineData(true, null, "destiny-2", false)]
    public void It_runs_in_its_games_while_on(bool off, string? games, string? open, bool runs) =>
        Assert.Equal(runs, new ExtensionConfig { Off = off, Games = games?.Split(',').ToList() }.IsOnFor(open));

    [Fact]
    public void The_list_is_saved_and_read_back_beside_the_config_folder()
    {
        var store = new SettingsStore(Path.Combine(folder, "settings.yaml"));
        store.SaveConfigFolder(@"D:\Games");
        ExtensionConfig[] saved =
        [
            new() { Name = "uBlock Origin Lite", Store = "ddkjiahejlhfcafbddmgiahcphecmpfh", Version = "2026.1223.54" },
            new() { Name = "Helper", Folder = "folder-helper", Version = "1.0", Off = true, Games = ["destiny-2", "warframe"] },
        ];
        store.SaveExtensions(saved);
        store.SaveExtensions(saved);   // a second save replaces the list instead of adding to it

        var (settings, error) = store.Load();
        Assert.Null(error);
        Assert.Equal(@"D:\Games", settings.ConfigFolder);
        Assert.Equivalent(saved, settings.Extensions, strict: true);
    }
}
