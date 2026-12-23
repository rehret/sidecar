using Avalonia.Media.Imaging;
using Sidecar.Core.IO;
using Sidecar.Core.Reference;

namespace Sidecar.App.Services.Pictures;

/// <summary>What a reference file holds, as far as its card and the search box need.</summary>
public sealed record FilePreview(Bitmap? Picture = null, CsvTable? Table = null, string? Text = null)
{
    private const int CardWidth = 480;
    private const long LargestFile = 50_000_000;

    /// <summary>Can run on any thread. A file that can't be shown gives an empty preview.</summary>
    public static FilePreview ReadPreview(string path)
    {
        try
        {
            if (new FileInfo(path).Length > LargestFile) return new FilePreview();
            var data = ReferenceFiles.Read(path);
            return ReferenceItem.KindOf(path) switch
            {
                ReferenceKind.Picture => new FilePreview(Picture: DecodePicture(data, CardWidth)),
                ReferenceKind.Table => new FilePreview(Table: CsvTable.Parse(data)),
                ReferenceKind.Text => new FilePreview(Text: TextFile.Decode(data).Text),
                _ => new FilePreview(),
            };
        }
        catch (Exception) { return new FilePreview(); }   // half copied, locked or not what its name says: opening it says what's wrong
    }

    /// <summary>The picture, no wider than that. Null when it can't be shown.</summary>
    public static Bitmap? DecodePicture(byte[] data, int widest)
    {
        if (ImageSize.ReadSize(data) is not { } size || size.Width * size.Height > ImageSize.MostPixels) return null;
        using var stream = new MemoryStream(data);
        return size.Width > widest ? Bitmap.DecodeToWidth(stream, widest) : new Bitmap(stream);
    }
}
