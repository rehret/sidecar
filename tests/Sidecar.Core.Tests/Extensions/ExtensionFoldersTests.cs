using Sidecar.Core.Extensions;

namespace Sidecar.Core.Tests.Extensions;

public sealed class ExtensionFoldersTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "sidecar-extensions-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }

    [Fact]
    public void Replacing_swaps_new_files_into_the_same_place()
    {
        var folders = new ExtensionFolders(root);
        var first = folders.Replace("abc", f => File.WriteAllText(Path.Combine(f, "manifest.json"), "1"));
        var second = folders.Replace("abc", f => File.WriteAllText(Path.Combine(f, "manifest.json"), "2"));

        Assert.Equal(first, second);
        Assert.Equal("2", File.ReadAllText(Path.Combine(second, "manifest.json")));
        Assert.Equal([second], Directory.GetDirectories(root));
    }

    [Fact]
    public void A_failure_while_filling_leaves_the_old_files()
    {
        var folders = new ExtensionFolders(root);
        var kept = folders.Replace("abc", f => File.WriteAllText(Path.Combine(f, "manifest.json"), "1"));

        Assert.Throws<InvalidDataException>(() => folders.Replace("abc", _ => throw new InvalidDataException("broken")));

        Assert.Equal("1", File.ReadAllText(Path.Combine(kept, "manifest.json")));
        Assert.Equal([kept], Directory.GetDirectories(root));
    }

    [Fact]
    public void A_copied_folder_gets_a_name_no_other_has()
    {
        var folders = new ExtensionFolders(root);
        Directory.CreateDirectory(folders.PathOf("folder-dark-reader"));

        Assert.Equal("folder-dark-reader-2", folders.NewFolderName("Dark Reader"));
        Assert.Equal("folder-extension", folders.NewFolderName("!!!"));
    }
}
