using Sidecar.App.Services;

namespace Sidecar.App.Tests;

public class AppVersionTests
{
    [Theory]
    [InlineData("1.2.0+9f23522aa0b1", "1.2.0 (9f23522)")]
    [InlineData("0.0.0-build.57+9f23522aa0b1", "0.0.0-build.57 (9f23522)")]
    [InlineData("1.2.0", "1.2.0")]
    [InlineData(null, "unknown")]
    public void A_build_is_named_by_its_version_and_commit(string? version, string shown) => Assert.Equal(shown, AppVersion.Shown(version));

    [Fact]
    public void A_build_made_by_hand_says_so() => Assert.StartsWith("0.0.0-dev", AppVersion.Text);
}
