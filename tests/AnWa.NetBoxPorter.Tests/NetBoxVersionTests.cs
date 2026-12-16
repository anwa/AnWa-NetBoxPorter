using AnWa.NetBoxPorter.Core.Api;

namespace AnWa.NetBoxPorter.Tests;

public sealed class NetBoxVersionTests
{
    [Theory]
    [InlineData("4.7.6", 4, 7, 6)]
    [InlineData("4.5", 4, 5, 0)]
    [InlineData("v4.5.1", 4, 5, 1)]
    [InlineData("4.7.6-Docker-5.1.2", 4, 7, 6)]
    [InlineData(" 4.10.0 ", 4, 10, 0)]
    public void VersionsAreParsed(string text, int major, int minor, int patch)
    {
        Assert.True(NetBoxVersion.TryParse(text, out NetBoxVersion version));
        Assert.Equal(new NetBoxVersion(major, minor, patch), version);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("4")]
    [InlineData("develop")]
    public void InvalidVersionsAreRejected(string? text)
    {
        Assert.False(NetBoxVersion.TryParse(text, out _));
    }

    [Theory]
    [InlineData("4.4.9", false)]
    [InlineData("4.5.0", true)]
    [InlineData("4.10.0", true)]
    [InlineData("5.0.0", true)]
    [InlineData("3.7.8", false)]
    public void MinimumSupportedVersionIs45(string text, bool supported)
    {
        Assert.True(NetBoxVersion.TryParse(text, out NetBoxVersion version));
        Assert.Equal(supported, version.IsSupported);
    }

    [Fact]
    public void VersionsCompareNumerically()
    {
        Assert.True(new NetBoxVersion(4, 10, 0) > new NetBoxVersion(4, 9, 9));
        Assert.Equal("4.5.0", NetBoxVersion.MinimumSupported.ToString());
    }
}
