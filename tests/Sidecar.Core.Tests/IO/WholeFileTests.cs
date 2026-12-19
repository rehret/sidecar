using Sidecar.Core.IO;

namespace Sidecar.Core.Tests.IO;

public sealed class WholeFileTests
{
    [Fact]
    public async Task A_file_that_is_being_read_for_a_moment_is_still_written()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "a.csv");
        File.WriteAllText(path, "old");
        var reading = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var release = Task.Run(async () => { await Task.Delay(60); reading.Dispose(); });
        WholeFile.Write(path, "new"u8.ToArray());
        await release;
        Assert.Equal("new", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(dir.Path));
    }

    [Fact]
    public void A_file_that_stays_locked_is_left_as_it_was()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "a.csv");
        File.WriteAllText(path, "old");
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.ThrowsAny<Exception>(() => WholeFile.Write(path, "new"u8.ToArray()));
        Assert.Equal("old", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(dir.Path));
    }
}
