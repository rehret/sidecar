using System.Text;
using Sidecar.Core.Reference;

namespace Sidecar.Core.Tests.Reference;

public sealed class PasteChoiceTests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 1];

    [Fact]
    public void Cells_copied_with_a_picture_of_them_are_a_table_first() =>
        Assert.Equal([ReferenceKind.Table, ReferenceKind.Picture, ReferenceKind.Text], PasteChoice.For("A\tB\n1\t2", Png).Select(c => c.Kind));

    [Fact]
    public void A_lone_address_is_a_page_but_one_in_a_sentence_is_text()
    {
        Assert.Equal((ReferenceKind.Page, "https://x.example/a"), PasteChoice.For(" https://x.example/a\n", null) is [var first, ..] ? (first.Kind, first.Url) : default);
        Assert.Equal(ReferenceKind.Text, Assert.Single(PasteChoice.For("see https://x.example/a", null)).Kind);
    }

    [Fact]
    public void Text_suggests_its_heading_as_the_title()
    {
        var text = Assert.Single(PasteChoice.For("## **Best builds**\r\n\r\nUse this one.", null));
        Assert.Equal("Best builds", text.Suggestion);
        Assert.Equal("## **Best builds**\n\nUse this one.\n", Encoding.UTF8.GetString(text.Data));
    }

    [Fact]
    public void Nothing_copied_gives_no_choices() => Assert.Empty(PasteChoice.For("  ", [1, 2, 3]));
}
