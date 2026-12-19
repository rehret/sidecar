using Sidecar.Core.IO;

namespace Sidecar.Core.Yaml;

public static class YamlFile
{
    /// <summary>YamlDotNet's scanner throws InvalidOperationException for some malformed text; report it like any other mistake.</summary>
    internal static T Read<T>(Func<T> parse)
    {
        try { return parse(); }
        catch (InvalidOperationException e) { throw new YamlDotNet.Core.YamlException("The text isn't valid YAML.", e); }
    }

    /// <summary>
    /// Reads the file fresh, applies the edits, checks the result still parses, and writes it back
    /// in its original encoding. Reading at edit time means changes made in another editor since
    /// Sidecar loaded the file are kept, not spliced over at stale positions.
    /// </summary>
    public static void Edit(string path, Action<YamlPatcher> edit)
    {
        var (before, after) = Preview(path, edit);
        if (!before.SameAs(after)) WholeFile.Write(path, after!);
    }

    /// <summary>The file as it is and as the edit would leave it, without writing. Null is no file.</summary>
    internal static (byte[]? Before, byte[]? After) Preview(string path, Action<YamlPatcher> edit)
    {
        var before = File.Exists(path) ? File.ReadAllBytes(path) : null;
        var (text, format) = before is null ? ("", TextFormat.Default) : TextFile.Decode(before);
        YamlPatcher patcher;
        try
        {
            patcher = new YamlPatcher(text);
            edit(patcher);
        }
        catch (YamlDotNet.Core.YamlException e)
        {
            throw new YamlPatchException($"{Path.GetFileName(path)} has a mistake in it that needs fixing first ({e.Message}); nothing was written.");
        }
        if (patcher.Text == text) return (before, before);
        try { YamlTree.Parse(patcher.Text); }
        catch (YamlDotNet.Core.YamlException e)
        {
            throw new YamlPatchException($"The edit would have left {Path.GetFileName(path)} invalid ({e.Message}); nothing was written.");
        }
        return (before, TextFile.Encode(patcher.Text, format));
    }
}
