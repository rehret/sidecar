using System.Text.Json;

namespace Sidecar.Core.Extensions;

/// <summary>What an extension's manifest.json says about it.</summary>
/// <param name="Popup">The page its button opens, relative to its folder; null when it has none.</param>
/// <param name="Icon">Its largest icon, relative to its folder; null when it has none.</param>
public sealed record ExtensionManifest(string Name, string Version, int ManifestVersion, string? Popup, string? Icon)
{
    /// <exception cref="InvalidDataException">There's no readable manifest.json in the folder.</exception>
    public static ExtensionManifest Read(string folder)
    {
        var path = Path.Combine(folder, "manifest.json");
        if (!File.Exists(path)) throw new InvalidDataException("There's no manifest.json in this folder, so it isn't an unpacked extension.");
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var root = document.RootElement;
            var name = Localized(folder, root, Text(root, "name") ?? Path.GetFileName(folder));
            var version = Text(root, "version") ?? "";
            var manifestVersion = root.TryGetProperty("manifest_version", out var number) && number.TryGetInt32(out var value) ? value : 0;
            var button = root.TryGetProperty("action", out var action) ? action : root.TryGetProperty("browser_action", out var old) ? old : default;
            var popup = button.ValueKind == JsonValueKind.Object ? Text(button, "default_popup") : null;
            var icon = LargestIcon(button.ValueKind == JsonValueKind.Object && button.TryGetProperty("default_icon", out var own) ? own : default)
                ?? LargestIcon(root.TryGetProperty("icons", out var icons) ? icons : default);
            return new ExtensionManifest(name, version, manifestVersion, string.IsNullOrEmpty(popup) ? null : popup, icon);
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"Its manifest.json can't be read: {e.Message}");
        }
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string? LargestIcon(JsonElement icons)
    {
        if (icons.ValueKind == JsonValueKind.String) return icons.GetString();
        if (icons.ValueKind != JsonValueKind.Object) return null;
        return icons.EnumerateObject().Where(i => i.Value.ValueKind == JsonValueKind.String)
            .OrderByDescending(i => int.TryParse(i.Name, out var size) ? size : 0).Select(i => i.Value.GetString()).FirstOrDefault();
    }

    /// <summary>"__MSG_extName__" is looked up in the default language's messages.</summary>
    private static string Localized(string folder, JsonElement root, string text)
    {
        if (!text.StartsWith("__MSG_", StringComparison.Ordinal) || !text.EndsWith("__", StringComparison.Ordinal)) return text;
        var key = text[6..^2];
        var language = Text(root, "default_locale") ?? "en";
        var messages = Path.Combine(folder, "_locales", language, "messages.json");
        if (!File.Exists(messages)) return key;
        using var document = JsonDocument.Parse(File.ReadAllText(messages));
        foreach (var entry in document.RootElement.EnumerateObject())
            if (string.Equals(entry.Name, key, StringComparison.OrdinalIgnoreCase) && Text(entry.Value, "message") is { } message) return message;
        return key;
    }
}
