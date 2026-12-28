using System.IO.Compression;
using System.Text;
using Sidecar.Core.Extensions;

namespace Sidecar.Core.Tests.Extensions;

public sealed class CrxFileTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "sidecar-crx-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { if (Directory.Exists(folder)) Directory.Delete(folder, true); }

    /// <summary>A package as the store makes it: "Cr24", the version, the header's length, a header, then the zip.</summary>
    internal static byte[] Package(int version, params (string Name, string Text)[] files)
    {
        var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, text) in files)
                using (var writer = new StreamWriter(archive.CreateEntry(name).Open())) writer.Write(text);
        var header = new byte[] { 1, 2, 3, 4, 5 };
        var package = new MemoryStream();
        package.Write("Cr24"u8);
        package.Write(BitConverter.GetBytes(version));
        package.Write(BitConverter.GetBytes(header.Length));
        if (version == 2) package.Write(BitConverter.GetBytes(0));
        package.Write(header);
        package.Write(zip.ToArray());
        return package.ToArray();
    }

    [Theory]
    [InlineData(3)]
    [InlineData(2)]
    public void A_package_unpacks_past_its_header(int version)
    {
        CrxFile.Unpack(Package(version, ("manifest.json", "{}"), ("js/a.js", "x")), folder);

        Assert.Equal("{}", File.ReadAllText(Path.Combine(folder, "manifest.json")));
        Assert.Equal("x", File.ReadAllText(Path.Combine(folder, "js", "a.js")));
    }

    [Fact]
    public void Something_else_is_refused()
    {
        var error = Assert.Throws<InvalidDataException>(() => CrxFile.Unpack(Encoding.UTF8.GetBytes("<html>not found</html>"), folder));
        Assert.Contains("isn't an extension package", error.Message);
    }
}
