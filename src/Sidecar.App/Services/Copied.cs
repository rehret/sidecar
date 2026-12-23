using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Sidecar.Core.Reference;

namespace Sidecar.App.Services;

/// <summary>What's on the clipboard, as reference material.</summary>
/// <param name="Files">Files copied in the file manager. Then there's nothing to choose.</param>
public sealed record Copied(IReadOnlyList<PasteChoice> Choices, IReadOnlyList<string> Files)
{
    public static async Task<Copied> ReadClipboard(IClipboard clipboard)
    {
        var files = (await clipboard.TryGetFilesAsync() ?? []).Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
        if (files.Count > 0) return new Copied([], files);
        byte[]? picture = null;
        using (var image = await clipboard.TryGetBitmapAsync())
        {
            if (image is not null)
            {
                using var data = new MemoryStream();
                image.Save(data, PngBitmapEncoderOptions.Default);
                picture = data.ToArray();
            }
        }
        return new Copied(PasteChoice.For(await clipboard.TryGetTextAsync(), picture), []);
    }
}
