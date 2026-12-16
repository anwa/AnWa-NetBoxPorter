using AnWa.NetBoxPorter.Core.Api;
using AnWa.NetBoxPorter.Tests.Support;

namespace AnWa.NetBoxPorter.Tests;

public sealed class NetBoxClientTests
{
    [Fact]
    public async Task StatusIsParsed()
    {
        var transport = new RecordedTransport().WithFixture("api/status/", "status-4.7.json");
        using var client = new NetBoxClient(transport);

        NetBoxStatus status = await client.GetStatusAsync(TestContext.Current.CancellationToken);

        Assert.Equal("4.7.6", status.NetBoxVersion);
        Assert.Equal("4.7.6-Docker-5.1.2", status.FullVersion);
        Assert.Equal("3.13.7", status.PythonVersion);
        Assert.Equal("5.2.9", status.DjangoVersion);
        Assert.Empty(status.Plugins);
        Assert.Equal(new NetBoxVersion(4, 7, 6), status.Version);
    }

    [Fact]
    public async Task PluginsAreParsedWithOptionalVersion()
    {
        var transport = new RecordedTransport().WithFixture("api/status/", "status-4.4-plugins.json");
        using var client = new NetBoxClient(transport);

        NetBoxStatus status = await client.GetStatusAsync(TestContext.Current.CancellationToken);

        Assert.Equal("0.16.0", status.Plugins["netbox_bgp"]);
        Assert.Null(status.Plugins["netbox_topology_views"]);
        Assert.Null(status.FullVersion);
    }

    [Fact]
    public async Task CurrentUserIsParsed()
    {
        var transport = new RecordedTransport().WithFixture("api/authentication-check/", "authentication-check.json");
        using var client = new NetBoxClient(transport);

        NetBoxUser user = await client.GetCurrentUserAsync(TestContext.Current.CancellationToken);

        Assert.Equal(7, user.Id);
        Assert.Equal("porter", user.Username);
        Assert.Equal(["Importers"], user.Groups);
        Assert.Equal(["DCIM write"], user.Permissions);
    }

    [Theory]
    [InlineData(401, "Anmeldung abgelehnt")]
    [InlineData(403, "Zugriff verweigert")]
    [InlineData(404, "Basis-URL")]
    [InlineData(500, "Serverfehler")]
    public async Task ErrorStatusBecomesAReadableException(int statusCode, string expected)
    {
        var transport = new RecordedTransport().With("api/status/", statusCode, """{"detail":"Invalid v2 token"}""");
        using var client = new NetBoxClient(transport);

        NetBoxApiException ex = await Assert.ThrowsAsync<NetBoxApiException>(() => client.GetStatusAsync(TestContext.Current.CancellationToken));

        Assert.Equal(statusCode, ex.StatusCode);
        Assert.Contains(expected, ex.Message, StringComparison.Ordinal);
        Assert.Contains("Invalid v2 token", ex.Message, StringComparison.Ordinal);
        Assert.Equal(statusCode is 401 or 403, ex.IsAuthenticationError);
    }

    [Fact]
    public async Task HtmlErrorPageIsHandled()
    {
        var transport = new RecordedTransport().With("api/status/", 502, "<html><body>Bad Gateway</body></html>");
        using var client = new NetBoxClient(transport);

        NetBoxApiException ex = await Assert.ThrowsAsync<NetBoxApiException>(() => client.GetStatusAsync(TestContext.Current.CancellationToken));

        Assert.Equal(502, ex.StatusCode);
        Assert.DoesNotContain("<html>", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NonJsonSuccessIsReported()
    {
        var transport = new RecordedTransport().With("api/status/", 200, "<html>login</html>");
        using var client = new NetBoxClient(transport);

        NetBoxApiException ex = await Assert.ThrowsAsync<NetBoxApiException>(() => client.GetStatusAsync(TestContext.Current.CancellationToken));

        Assert.Contains("kein JSON", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LongDetailIsTruncated()
    {
        string detail = new('x', 1000);
        var transport = new RecordedTransport().With("api/status/", 400, $$"""{"detail":"{{detail}}"}""");
        using var client = new NetBoxClient(transport);

        NetBoxApiException ex = await Assert.ThrowsAsync<NetBoxApiException>(() => client.GetStatusAsync(TestContext.Current.CancellationToken));

        Assert.True(ex.Message.Length < 500);
    }

    [Fact]
    public void DisposeDisposesTheTransport()
    {
        var transport = new RecordedTransport();

        new NetBoxClient(transport).Dispose();

        Assert.True(transport.Disposed);
    }
}
