using Sidecar.Core.Config;

namespace Sidecar.Core.Tests.Config;

public class SettingsStoreTests
{
    [Fact]
    public void Missing_file_gives_the_default_config_folder()
    {
        using var dir = new TempDir();
        var (settings, error) = new SettingsStore(dir.Combine("settings.yaml")).Load();
        Assert.Null(error);
        Assert.Equal(AppSettings.DefaultConfigFolder, settings.EffectiveConfigFolder);
    }

    [Fact]
    public void Saving_creates_the_file_and_keeps_existing_comments()
    {
        using var dir = new TempDir();
        var path = dir.Combine("sub", "settings.yaml");
        var store = new SettingsStore(path);
        store.SaveConfigFolder(@"D:\Games\Sidecar");
        Assert.Equal(@"D:\Games\Sidecar", store.Load().Settings.ConfigFolder);

        File.WriteAllText(path, "# mine\nconfigFolder: x # old\n");
        store.SaveConfigFolder(@"E:\Other");
        Assert.Equal("# mine\nconfigFolder: E:\\Other # old\n", File.ReadAllText(path));
    }

    [Fact]
    public void Broken_file_reports_an_error_and_uses_defaults()
    {
        using var dir = new TempDir();
        var path = dir.Combine("settings.yaml");
        File.WriteAllText(path, "configFolder: [\n");
        var (settings, error) = new SettingsStore(path).Load();
        Assert.NotNull(error);
        Assert.Null(settings.ConfigFolder);
    }
}
