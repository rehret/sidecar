#:package Svg.Skia@3.7.0
// Makes src/Sidecar.App/Assets/Sidecar.ico from art/Sidecar.svg. From the repository root: dotnet run art/make-icon.cs -- art/Sidecar.svg src/Sidecar.App/Assets
using SkiaSharp;
using Svg.Skia;

var (svgPath, outFolder) = (args[0], args[1]);
int[] sizes = [16, 20, 24, 32, 40, 48, 64, 256];
using var svg = new SKSvg();
svg.Load(svgPath);
var picture = svg.Picture!;
var pngs = new List<(int Size, byte[] Data)>();
foreach (var size in sizes)
{
    using var bitmap = new SKBitmap(size, size, SKColorType.Rgba8888, SKAlphaType.Premul);
    using var canvas = new SKCanvas(bitmap);
    canvas.Clear(SKColors.Transparent);
    var scale = size / picture.CullRect.Width;
    canvas.Scale(scale);
    canvas.DrawPicture(picture);
    using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
    pngs.Add((size, data.ToArray()));
}
using var ico = new BinaryWriter(File.Create(Path.Combine(outFolder, "Sidecar.ico")));
ico.Write((short)0); ico.Write((short)1); ico.Write((short)pngs.Count);
var offset = 6 + 16 * pngs.Count;
foreach (var (size, data) in pngs)
{
    ico.Write((byte)(size >= 256 ? 0 : size)); ico.Write((byte)(size >= 256 ? 0 : size));
    ico.Write((byte)0); ico.Write((byte)0); ico.Write((short)1); ico.Write((short)32);
    ico.Write(data.Length); ico.Write(offset);
    offset += data.Length;
}
foreach (var (_, data) in pngs) ico.Write(data);
Console.WriteLine($"Wrote {pngs.Count} sizes.");
