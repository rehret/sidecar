using Sidecar.Core.Extensions;

namespace Sidecar.Core.Tests.Extensions;

public sealed class ExtensionManifestTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("sidecar-manifest-").FullName;

    public void Dispose() => Directory.Delete(folder, true);

    [Fact]
    public void A_name_from_its_messages_its_button_and_largest_icon()
    {
        File.WriteAllText(Path.Combine(folder, "manifest.json"), """
            { "manifest_version": 3, "name": "__MSG_extName__", "version": "2026.1223.54", "default_locale": "en",
              "icons": { "16": "img/16.png", "128": "img/128.png", "32": "img/32.png" },
              "action": { "default_popup": "popup.html" } }
            """);
        Directory.CreateDirectory(Path.Combine(folder, "_locales", "en"));
        File.WriteAllText(Path.Combine(folder, "_locales", "en", "messages.json"), """{ "extName": { "message": "uBlock Origin Lite" } }""");

        Assert.Equal(new ExtensionManifest("uBlock Origin Lite", "2026.1223.54", 3, "popup.html", "img/128.png"), ExtensionManifest.Read(folder));
    }

    [Fact]
    public void One_without_a_button_has_no_popup()
    {
        File.WriteAllText(Path.Combine(folder, "manifest.json"), """{ "manifest_version": 2, "name": "Old", "version": "1" }""");

        Assert.Equal(new ExtensionManifest("Old", "1", 2, null, null), ExtensionManifest.Read(folder));
    }

    [Fact]
    public void A_folder_without_a_manifest_isnt_an_extension() =>
        Assert.Contains("no manifest.json", Assert.Throws<InvalidDataException>(() => ExtensionManifest.Read(folder)).Message);
}
