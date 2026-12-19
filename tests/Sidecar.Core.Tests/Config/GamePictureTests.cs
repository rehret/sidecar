using Sidecar.Core.Config;
using Sidecar.Core.Notes;

namespace Sidecar.Core.Tests.Config;

public sealed class GamePictureTests : IDisposable
{
    private sealed class Bin(Action<string> delete) : IRecycleBin
    {
        public void Delete(string path) => delete(path);
        public void DeleteFolder(string path) => throw new NotSupportedException();
    }

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 1], Jpg = [0xFF, 0xD8, 0xFF, 1];
    private readonly string folder = Directory.CreateTempSubdirectory("sidecar-picture").FullName;
    public void Dispose() => Directory.Delete(folder, true);

    [Fact]
    public void The_old_picture_goes_only_once_the_new_one_is_on_the_disk()
    {
        GamePicture.Set(folder, Png, new Bin(File.Delete));
        var waiting = 0;
        GamePicture.Set(folder, Jpg, new Bin(path =>
        {
            waiting = Directory.GetFiles(folder, "*.tmp").Count(f => File.ReadAllBytes(f).SequenceEqual(Jpg));
            File.Delete(path);
        }));
        Assert.Equal(1, waiting);
        Assert.Equal("picture.jpg", Path.GetFileName(Assert.Single(Directory.GetFiles(folder))));
    }

    [Fact]
    public void The_old_picture_stays_when_it_cannot_be_recycled()
    {
        GamePicture.Set(folder, Png, new Bin(File.Delete));
        Assert.Throws<IOException>(() => GamePicture.Set(folder, Jpg, new Bin(_ => throw new IOException())));
        Assert.Equal("picture.png", Path.GetFileName(Assert.Single(Directory.GetFiles(folder))));
    }
}
