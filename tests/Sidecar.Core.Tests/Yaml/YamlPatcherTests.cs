using System.Text;
using Sidecar.Core.IO;
using Sidecar.Core.Yaml;

namespace Sidecar.Core.Tests.Yaml;

public class YamlPatcherTests
{
    [Fact]
    public void Set_replaces_only_the_value_and_keeps_inline_comment_spacing()
    {
        var p = new YamlPatcher("name: Elden Ring   # display name\n");
        p.Set(["name"], "Nightreign");
        Assert.Equal("name: Nightreign   # display name\n", p.Text);
    }

    [Fact]
    public void Set_fills_an_empty_value()
    {
        var p = new YamlPatcher("process:\nname: A\n");
        p.Set(["process"], "game.exe");
        Assert.Equal("process: game.exe\nname: A\n", p.Text);
    }

    [Fact]
    public void Set_on_an_empty_file_adds_the_key()
    {
        var p = new YamlPatcher("");
        p.Set(["name"], "A");
        Assert.Equal("name: A\n", p.Text);
    }

    [Fact]
    public void Append_puts_the_item_before_trailing_comments()
    {
        var p = new YamlPatcher("pages:\n  - title: A\n    url: https://a\n\n# later\napps: []\n");
        p.Append(["pages"], [new("title", "B"), new("url", "https://b")]);
        Assert.Equal("pages:\n  - title: A\n    url: https://a\n  - title: B\n    url: https://b\n\n# later\napps: []\n", p.Text);
    }

    [Fact]
    public void Setting_a_block_list_edits_items_in_place_and_keeps_their_comments()
    {
        var p = new YamlPatcher("apps:\n  - name: T\n    args:\n      - a # keep\n      - b\n      - z\n    autostart: true\n");
        p.Set(["apps", 0, "args"], new[] { "a", "c" });
        Assert.Equal("apps:\n  - name: T\n    args:\n      - a # keep\n      - c\n    autostart: true\n", p.Text);
        p.Set(["apps", 0, "args"], new[] { "a", "c", "d e" });
        Assert.Equal("apps:\n  - name: T\n    args:\n      - a # keep\n      - c\n      - d e\n    autostart: true\n", p.Text);
    }

    [Theory]
    [InlineData("pages: # none yet\napps: []\n", "pages: # none yet\n  - title: B\n    url: https://b\napps: []\n")]
    [InlineData("pages: [] # none yet\n", "pages: # none yet\n  - title: B\n    url: https://b\n")]
    public void Adding_to_an_empty_list_keeps_its_comment_on_the_key_line(string before, string after)
    {
        var p = new YamlPatcher(before);
        p.Append(["pages"], [new("title", "B"), new("url", "https://b")]);
        Assert.Equal(after, p.Text);
    }

    [Theory]
    [InlineData("base: &b x\nname: *b\n", "name")]
    [InlineData("m: {a: 1}\n", "m.b")]
    public void Unsafe_edits_throw_and_leave_text_alone(string yaml, string dotted)
    {
        var p = new YamlPatcher(yaml);
        var path = dotted.Split('.').Cast<object>().ToList();
        Assert.Throws<YamlPatchException>(() => p.Set(path, "v"));
        Assert.Equal(yaml, p.Text);
    }

    [Fact]
    public void Rendering_quotes_only_when_needed()
    {
        Assert.Equal(@"C:\Apps\x.exe", YamlScalar.Render(@"C:\Apps\x.exe"));
        Assert.Equal("https://a.b/c?d=1#e", YamlScalar.Render("https://a.b/c?d=1#e"));
        Assert.Equal("'yes'", YamlScalar.Render("yes"));
        Assert.Equal("'Q: A'", YamlScalar.Render("Q: A"));
        Assert.Equal("'it''s # here'", YamlScalar.Render("it's # here"));
        Assert.Equal("'42'", YamlScalar.Render("42"));
        Assert.Equal("\"a\\nb\"", YamlScalar.Render("a\nb"));
    }
}

public class YamlFileTests
{
    [Fact]
    public void Edit_keeps_bom_and_crlf_and_reads_the_file_fresh()
    {
        using var dir = new TempDir();
        var path = dir.Combine("game.yaml");
        File.WriteAllBytes(path, [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("name: A\r\n# note\r\n")]);

        // Another editor changes the file after Sidecar first read it; the edit must not splice at old positions.
        File.WriteAllBytes(path, [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("# added elsewhere\r\nname: A\r\n# note\r\n")]);
        YamlFile.Edit(path, p => p.Set(["name"], "B"));

        var bytes = File.ReadAllBytes(path);
        Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
        Assert.Equal("# added elsewhere\r\nname: B\r\n# note\r\n", Encoding.UTF8.GetString(bytes[3..]));
    }

    [Fact]
    public void Edit_that_throws_writes_nothing()
    {
        using var dir = new TempDir();
        var path = dir.Combine("game.yaml");
        File.WriteAllText(path, "m: {a: 1}\n");
        Assert.Throws<YamlPatchException>(() => YamlFile.Edit(path, p => p.Set(["m", "b"], "v")));
        Assert.Equal("m: {a: 1}\n", File.ReadAllText(path));
    }
}
