using AnWa.NetBoxPorter.Core.Export;

namespace AnWa.NetBoxPorter.Tests;

public sealed class ExportFilterTests
{
    [Theory]
    [InlineData("site=hq", null, "site", "hq")]
    [InlineData(" status = active ", null, "status", "active")]
    [InlineData("dcim.devices:status=planned", "dcim.devices", "status", "planned")]
    [InlineData("q=a=b", null, "q", "a=b")]
    [InlineData("q=10:00", null, "q", "10:00")]
    [InlineData("description=", null, "description", "")]
    public void Parses(string text, string? scope, string name, string value)
    {
        ExportFilter filter = ExportFilter.Parse(text);

        Assert.Equal(new ExportFilter(scope, name, value), filter);
    }

    [Theory]
    [InlineData("site")]
    [InlineData("=hq")]
    [InlineData("dcim.devices:")]
    [InlineData("limit=5")]
    [InlineData("offset=5")]
    [InlineData("omit=tags")]
    [InlineData("dcim.devices:brief=1")]
    public void RefusesInvalidAndReservedFilters(string text)
    {
        Assert.Throws<FormatException>(() => ExportFilter.Parse(text));
    }

    [Fact]
    public void FormatsBackToItsInput()
    {
        Assert.Equal("dcim.devices:status=planned", ExportFilter.Parse("dcim.devices:status=planned").ToString());
        Assert.Equal("site=hq", ExportFilter.Parse("site=hq").ToString());
    }
}
