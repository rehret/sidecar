using SkiaSharp;

namespace Sidecar.App.Services.Pictures;

/// <summary>Reads an image's size without decoding it, and makes icons small: a small file can hold a picture that takes gigabytes.</summary>
public static class ImageSize
{
    /// <summary>Larger ones aren't opened.</summary>
    public const long MostPixels = 100_000_000;

    /// <summary>Null when it isn't an image that can be shown.</summary>
    public static (long Width, long Height)? ReadSize(byte[] data)
    {
        using var image = SKCodec.Create(new SKMemoryStream(data));
        return image is null ? null : (image.Info.Width, image.Info.Height);
    }

    /// <summary>The image as it is, or as a PNG that fits in a square of that size.</summary>
    public static byte[] ShrinkToFit(byte[] data, int largestSide)
    {
        if (ReadSize(data) is not { } size || Math.Max(size.Width, size.Height) <= largestSide) return data;
        using var image = SKBitmap.Decode(data) ?? throw new ArgumentException("That picture couldn't be read.");
        var scale = (double)largestSide / Math.Max(image.Width, image.Height);
        using var small = image.Resize(new SKSizeI(Math.Max(1, (int)(image.Width * scale)), Math.Max(1, (int)(image.Height * scale))), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear))
            ?? throw new ArgumentException("That picture couldn't be made smaller.");
        using var png = small.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }
}
