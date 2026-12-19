using System.Text;
using Sidecar.Core.Reference;

namespace Sidecar.Core.Tests.Reference;

public sealed class CsvTableTests
{
    private static CsvTable Parse(string text) => CsvTable.Parse(Encoding.UTF8.GetBytes(text));
    private static string Written(CsvTable table) => Encoding.UTF8.GetString(table.ToBytes());

    [Fact]
    public void Quotes_line_breaks_and_uneven_rows_are_read()
    {
        var table = Parse("Key,Where\r\n\"a, b\",\"two\nlines \"\"here\"\"\"\r\n\r\nshort\r\n\"odd\" one,x,extra\r\n");
        Assert.Equal(["Key", "Where", ""], table.Headings);
        Assert.Equal([["a, b", "two\nlines \"here\"", ""], ["short", "", ""], ["\"odd\" one", "x", "extra"]], table.Rows);
    }

    [Fact]
    public void Changing_a_cell_keeps_the_separator_line_endings_and_everything_else()
    {
        var table = Parse("Naam;Kans\r\nZoë;2,5\r\nBo;\"a;b\"\r\n");
        Assert.Equal(["Naam", "Kans"], table.Headings);
        Assert.Equal("Naam;Kans\r\nZoë;3,5\r\nBo;\"a;b\"\r\n", Written(table.WithCell(0, 1, "3,5")));
    }

    [Fact]
    public void Text_in_the_western_code_page_stays_in_it_until_it_no_longer_fits()
    {
        byte[] data = [.. "A,B\n"u8, (byte)'Z', 0xEB, (byte)',', 0x80, (byte)'\n'];
        var table = CsvTable.Parse(data);
        Assert.Equal(["Zë", "€"], table.Rows[0]);
        Assert.Equal(data, table.ToBytes());
        Assert.Equal(["Zë", "地"], CsvTable.Parse(table.WithCell(0, 1, "地").ToBytes()).Rows[0]);
    }

    [Fact]
    public void Copied_cells_become_a_table_excel_reads_right()
    {
        var table = CsvTable.FromCopied("Key\tWhere\r\nMarsh key\tBunker\r\n")!;
        Assert.Equal([["Marsh key", "Bunker"]], table.Rows);
        Assert.True(table.ToBytes().AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]));
    }

    [Theory]
    [InlineData("one line\twith a tab")]
    [InlineData("A guide\nKey\tWhere\na\tb")]
    [InlineData("plain\ntext")]
    public void Other_text_is_not_a_table(string text) => Assert.Null(CsvTable.FromCopied(text));

    [Fact]
    public void An_empty_last_cell_survives_and_so_does_an_empty_row()
    {
        var table = CsvTable.FromCopied("A\tB\nx\t")!;
        Assert.Equal([["x", ""]], table.Rows);
        Assert.Equal(2, CsvTable.Parse(Parse("A\nx\n").WithNewRow().ToBytes()).Rows.Count);
        Assert.Empty(table.WithoutRow(0).Rows);
        Assert.Empty(Parse("").Headings);
    }

    [Theory]
    [InlineData("a,1\n\nb,2\n\n\n# mine\n\n")]
    [InlineData("sep=;\r\na;1,5\r\nb;2\r\n")]
    [InlineData("\nlist\n\"\"\nx\n")]
    public void Writing_keeps_empty_lines_short_rows_and_the_separator_line(string text) => Assert.Equal(text, Written(Parse(text)));

    [Fact]
    public void A_separator_line_is_not_the_headings()
    {
        var table = Parse("sep=;\r\nName;Cost\r\nBo;1,5\r\n");
        Assert.Equal(["Name", "Cost"], table.Headings);
        Assert.Equal("sep=;\r\nName;Cost\r\nBo;2\r\n;\r\n", Written(table.WithCell(0, 1, "2").WithNewRow()));
    }

    [Fact]
    public void Amounts_sort_by_what_they_stand_for() =>
        Assert.Equal(["-$5", "900", "1 200", "1.5k", "10k", "2M"], CellOrder.Sort(["2M", "10k", "900", "-$5", "1.5k", "1 200"], c => c, false));

    [Theory]
    [InlineData("2.5%", 2.5)]
    [InlineData("2,5%", 2.5)]
    [InlineData("1,200 gold", 1200.0)]
    [InlineData("x1.4", 1.4)]
    [InlineData("-3", -3.0)]
    [InlineData("one per run", null)]
    [InlineData("3 of 4", null)]
    public void Numbers_are_found_in_cells(string cell, double? number) => Assert.Equal(number, CellOrder.NumberIn(cell));

    [Fact]
    public void Columns_sort_by_number_with_empty_cells_last_either_way()
    {
        string[] cells = ["10%", "", "b", "2%", "a"];
        Assert.Equal(["2%", "10%", "a", "b", ""], CellOrder.Sort(cells, c => c, false));
        Assert.Equal(["b", "a", "10%", "2%", ""], CellOrder.Sort(cells, c => c, true));
    }
}
