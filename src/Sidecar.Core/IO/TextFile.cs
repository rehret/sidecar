using System.Text;

namespace Sidecar.Core.IO;

/// <summary>How a text file was stored, so writing it back keeps its encoding, byte order mark and line endings.</summary>
public sealed record TextFormat(Encoding Encoding, string Newline)
{
    /// <summary>New files: UTF-8 without a byte order mark, \n line endings.</summary>
    public static readonly TextFormat Default = new(new UTF8Encoding(false), "\n");
}

public static class TextFile
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, throwOnInvalidBytes: true);

    public static (string Text, TextFormat Format) Read(string path) => Decode(File.ReadAllBytes(path));

    public static (string Text, TextFormat Format) Decode(byte[] bytes)
    {
        Encoding encoding;
        int skip;
        if (bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) { encoding = new UTF8Encoding(true); skip = 3; }
        else if (bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE])) { encoding = new UnicodeEncoding(false, true); skip = 2; }
        else if (bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF])) { encoding = new UnicodeEncoding(true, true); skip = 2; }
        else { encoding = new UTF8Encoding(false); skip = 0; }

        string text;
        if (encoding is UTF8Encoding)
        {
            try { text = StrictUtf8.GetString(bytes, skip, bytes.Length - skip); }
            catch (DecoderFallbackException)
            {
                // Not UTF-8: Latin-1 maps every byte to one char, so the bytes round-trip unchanged.
                encoding = Encoding.Latin1;
                text = encoding.GetString(bytes);
            }
        }
        else text = encoding.GetString(bytes, skip, bytes.Length - skip);

        return (text, new TextFormat(encoding, DetectNewline(text)));
    }

    public static string DetectNewline(string text)
    {
        var i = text.IndexOf('\n');
        return i > 0 && text[i - 1] == '\r' ? "\r\n" : "\n";
    }

    /// <summary>Converts any line endings in text to the given newline.</summary>
    public static string NormalizeNewlines(string text, string newline) =>
        text.Replace("\r\n", "\n").Replace("\n", newline);

    /// <summary>Writes through a temporary file in the same folder, so a crash never leaves half a file.</summary>
    public static void Write(string path, string text, TextFormat format)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(folder);
        var temp = Path.Combine(folder, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
            {
                stream.Write(format.Encoding.GetPreamble());
                stream.Write(format.Encoding.GetBytes(text));
            }
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
