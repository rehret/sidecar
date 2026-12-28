namespace Sidecar.App.Services;

/// <summary>The browser profile's extensions, which every web page shares.</summary>
public interface IExtensionProfile
{
    /// <summary>Adds the extension in a folder, or takes its new files when it's there already. Its id comes from the folder.</summary>
    Task<string> AddAsync(string folder);

    Task SetOnAsync(string id, bool on);

    /// <summary>Removes it, and with it the settings it kept.</summary>
    Task RemoveAsync(string id);
}
