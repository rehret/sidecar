using SkiaSharp;

namespace Sidecar.App.Services.Pictures;

/// <summary>A picture for a web page card: cut from a page's snapshot or a downloaded picture, and no larger than a card needs.</summary>
public static class CardPicture
{
    /// <summary>The widest a card's picture is kept.</summary>
    internal const int WidestPicture = 960;

    private const int SmallPictureWidth = 320;

    /// <summary>Part of a picture, or all of it, no larger than a card needs. Null when it can't be read or is all one color.</summary>
    /// <param name="part">Left, top, width and height, in the units of <paramref name="width"/>.</param>
    /// <param name="width">The width <paramref name="part"/> is measured against; 0 for a whole picture that was downloaded.</param>
    public static byte[]? Cut(byte[] data, double[]? part, double width)
    {
        if (ImageSize.ReadSize(data) is not { } size || size.Width * size.Height > ImageSize.MostPixels) return null;
        using var image = SKBitmap.Decode(data);
        if (image is null) return null;
        var whole = SKRectI.Create(image.Width, image.Height);
        var from = whole;
        if (part is not null)
        {
            var scale = image.Width / width;
            var scaled = SKRect.Create((float)(part[0] * scale), (float)(part[1] * scale), (float)(part[2] * scale), (float)(part[3] * scale));
            from = SKRectI.Round(scaled);
            if (!from.IntersectsWith(whole)) return null;
            from.Intersect(whole);
        }
        if (from.Width < 2 || from.Height < 2 || IsBlank(image, from)) return null;

        // A small downloaded picture, such as an item's, would be blown up on a card.
        var isSmallDownload = part is null && width == 0 && from.Width < SmallPictureWidth;
        if (isSmallDownload) return CreatePlate(image);
        // So would a small, squarish one cut from a page; it goes on the page's own color.
        var isSmallCut = part is [_, _, var partWidth, var partHeight] && partWidth < SmallPictureWidth && partWidth < partHeight * 1.5;
        if (isSmallCut)
        {
            using var small = new SKBitmap();
            if (image.ExtractSubset(small, from)) return CreatePlate(small, small.GetPixel(1, 1));
        }

        var shrink = Math.Min(1, (double)WidestPicture / from.Width);
        var cutSize = new SKImageInfo((int)Math.Max(1, from.Width * shrink), (int)Math.Max(1, from.Height * shrink));
        using var surface = SKSurface.Create(cutSize);
        surface.Canvas.Clear(SKColors.White);
        using var source = SKImage.FromBitmap(image);
        var target = SKRect.Create(surface.Canvas.DeviceClipBounds.Width, surface.Canvas.DeviceClipBounds.Height);
        surface.Canvas.DrawImage(source, from, target, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        using var cut = surface.Snapshot();
        using var encoded = cut.Encode(SKEncodedImageFormat.Jpeg, 88);
        return encoded.ToArray();
    }

    /// <summary>A small picture, such as an item's, in the middle of a darker shade of itself, so a card doesn't blow it up or cut it off.</summary>
    /// <param name="around">The page's color around it, when it's cut from one.</param>
    private static byte[] CreatePlate(SKBitmap image, SKColor? around = null)
    {
        const int PlateWidth = 480, PlateHeight = 270;
        // The picture's average color, weighted by how opaque each pixel is; every other pixel is enough.
        double red = 0, green = 0, blue = 0, weight = 1;
        for (var y = 0; y < image.Height; y += 2)
        {
            for (var x = 0; x < image.Width; x += 2)
            {
                var color = image.GetPixel(x, y);
                red += color.Red * color.Alpha;
                green += color.Green * color.Alpha;
                blue += color.Blue * color.Alpha;
                weight += color.Alpha;
            }
        }
        SKColor Shade(double darkness) => new((byte)(24 + red / weight * darkness), (byte)(24 + green / weight * darkness), (byte)(24 + blue / weight * darkness));

        using var surface = SKSurface.Create(new SKImageInfo(PlateWidth, PlateHeight));
        if (around is { } pageColor)
        {
            surface.Canvas.Clear(pageColor);
        }
        else
        {
            using var paint = new SKPaint();
            paint.Shader = SKShader.CreateRadialGradient(new SKPoint(PlateWidth / 2f, PlateHeight / 2f), PlateWidth * .6f, [Shade(.45), Shade(.12)], SKShaderTileMode.Clamp);
            surface.Canvas.DrawPaint(paint);
        }
        var scale = Math.Min(1.7f, Math.Min(PlateHeight * .8f / image.Height, PlateWidth * .8f / image.Width));
        var (width, height) = (image.Width * scale, image.Height * scale);
        using var source = SKImage.FromBitmap(image);
        surface.Canvas.DrawImage(source, SKRect.Create((PlateWidth - width) / 2, (PlateHeight - height) / 2, width, height), new SKSamplingOptions(SKCubicResampler.Mitchell));
        using var plate = surface.Snapshot();
        using var encoded = plate.Encode(SKEncodedImageFormat.Jpeg, 90);
        return encoded.ToArray();
    }

    /// <summary>Whether a part of a picture is all one color, judged on a grid of points.</summary>
    private static bool IsBlank(SKBitmap image, SKRectI part)
    {
        const int Steps = 24;
        var first = image.GetPixel(part.Left, part.Top);
        for (var y = 0; y < Steps; y++)
        {
            for (var x = 0; x < Steps; x++)
            {
                if (image.GetPixel(part.Left + part.Width * x / Steps, part.Top + part.Height * y / Steps) != first) return false;
            }
        }
        return true;
    }
}
