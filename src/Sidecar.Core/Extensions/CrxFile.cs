using System.IO.Compression;

namespace Sidecar.Core.Extensions;

/// <summary>A Chrome extension package: a header with its signatures, then a zip of its files.</summary>
public static class CrxFile
{
    /// <summary>Writes the extension's files into a folder.</summary>
    /// <exception cref="InvalidDataException">It isn't a package Chrome makes.</exception>
    public static void Unpack(byte[] package, string folder)
    {
        if (package.Length < 12 || package[0] != 'C' || package[1] != 'r' || package[2] != '2' || package[3] != '4')
            throw new InvalidDataException("This isn't an extension package from the Chrome Web Store.");
        var version = BitConverter.ToUInt32(package, 4);
        var start = version switch
        {
            3 => 12 + (long)BitConverter.ToUInt32(package, 8),
            2 => 16 + (long)BitConverter.ToUInt32(package, 8) + BitConverter.ToUInt32(package, 12),
            _ => throw new InvalidDataException($"Sidecar can't read version {version} extension packages."),
        };
        if (start >= package.Length) throw new InvalidDataException("The extension package ends early.");
        using var zip = new ZipArchive(new MemoryStream(package, (int)start, package.Length - (int)start), ZipArchiveMode.Read);
        zip.ExtractToDirectory(folder, overwriteFiles: true);
    }
}
