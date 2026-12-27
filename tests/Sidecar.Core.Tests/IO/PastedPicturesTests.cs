using Sidecar.Core.IO;

namespace Sidecar.Core.Tests.IO;

public class PastedPicturesTests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];
    private static readonly DateOnly Today = new(2026, 12, 26);

    [Fact]
    public void A_picture_is_saved_in_the_pictures_folder_beside_the_text_and_linked_from_there()
    {
        using var dir = new TempDir();
        var markdown = PastedPictures.SaveBeside(dir.Combine("Merchants.md"), Png, Today);
        Assert.Equal("![](pictures/2026-12-26-1.png)", markdown);
        Assert.Equal(Png, File.ReadAllBytes(dir.Combine("pictures", "2026-12-26-1.png")));
    }

    [Fact]
    public void A_name_already_taken_counts_up_and_leaves_the_other_picture_alone()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.Combine("pictures"));
        File.WriteAllBytes(dir.Combine("pictures", "2026-12-26-1.png"), [9]);
        Assert.Equal("![](pictures/2026-12-26-2.png)", PastedPictures.SaveBeside(dir.Combine("Merchants.md"), Png, Today));
        Assert.Equal([9], File.ReadAllBytes(dir.Combine("pictures", "2026-12-26-1.png")));
    }

    [Fact]
    public void What_isnt_a_picture_is_not_saved()
    {
        using var dir = new TempDir();
        Assert.Null(PastedPictures.SaveBeside(dir.Combine("Merchants.md"), [1, 2, 3], Today));
        Assert.False(Directory.Exists(dir.Combine("pictures")));
    }
}
