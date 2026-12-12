using EchoPanel.Core.Updates;

namespace EchoPanel.Core.Tests;

public sealed class UpdatesTests
{
    [Theory]
    [InlineData("1.0.57", 57)]
    [InlineData("v1.0.57", 57)]
    [InlineData("1.0.57+9f86d08", 57)]
    public void Parses_release_versions(string text, int build)
    {
        Assert.True(ReleaseVersion.TryParse(text, out var v));
        Assert.Equal(build, v.Build);
    }

    [Theory]
    [InlineData("2.0.1")]
    [InlineData("1.0")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("v1.0.x")]
    public void Refuses_anything_else(string? text) => Assert.False(ReleaseVersion.TryParse(text, out _));

    [Fact]
    public void Compares_by_build_and_prints_tag()
    {
        Assert.True(new ReleaseVersion(58) > new ReleaseVersion(57));
        Assert.Equal("v1.0.57", new ReleaseVersion(57).Tag);
        Assert.Equal("1.0.57", new ReleaseVersion(57).ToString());
    }
}
