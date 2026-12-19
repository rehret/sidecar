using SkiaSharp;

namespace Sidecar.App.Services;

/// <summary>Reads an image's size without decoding it: a small file can hold a picture that takes gigabytes.</summary>
public static class ImageSize
{
    /// <summary>Larger ones aren't opened.</summary>
    public const long MostPixels = 100_000_000;

    /// <summary>Null when it isn't an image that can be shown.</summary>
    public static (long Width, long Height)? Of(byte[] data)
    {
        using var image = SKCodec.Create(new SKMemoryStream(data));
        return image is null ? null : (image.Info.Width, image.Info.Height);
    }
}
