using System.Text;
using Sidecar.Core.IO;

namespace Sidecar.Core.Tests.IO;

public class TextFileTests
{
    [Theory]
    [InlineData(new byte[] { 0xEF, 0xBB, 0xBF, (byte)'a', (byte)'\r', (byte)'\n' })]
    [InlineData(new byte[] { (byte)'a', (byte)'\n', 0xC3, 0xA9 })]          // UTF-8 é
    [InlineData(new byte[] { (byte)'a', 0xE9, (byte)'\r', (byte)'\n' })]     // Windows-1252 é, not valid UTF-8
    [InlineData(new byte[] { 0xFF, 0xFE, (byte)'a', 0, (byte)'\n', 0 })]     // UTF-16 LE
    public void Read_then_write_round_trips_bytes(byte[] bytes)
    {
        using var dir = new TempDir();
        var path = dir.Combine("note.md");
        File.WriteAllBytes(path, bytes);
        var (text, format) = TextFile.Read(path);
        TextFile.Write(path, text, format);
        Assert.Equal(bytes, File.ReadAllBytes(path));
    }

    [Fact]
    public void Newlines_are_detected_and_normalized()
    {
        Assert.Equal("\r\n", TextFile.DetectNewline("a\r\nb"));
        Assert.Equal("\n", TextFile.DetectNewline("a\nb"));
        Assert.Equal("a\r\nb\r\nc", TextFile.NormalizeNewlines("a\nb\r\nc", "\r\n"));
    }

    [Fact]
    public void Write_leaves_no_temporary_files()
    {
        using var dir = new TempDir();
        TextFile.Write(dir.Combine("x.md"), "hi", TextFormat.Default);
        Assert.Equal(["x.md"], Directory.GetFiles(dir.Path).Select(Path.GetFileName));
        Assert.Equal("hi", Encoding.UTF8.GetString(File.ReadAllBytes(dir.Combine("x.md"))));
    }
}
