using AnWa.NetBoxPorter.Core.Api;
using AnWa.NetBoxPorter.Core.Profiles;
using AnWa.NetBoxPorter.Core.Security;
using AnWa.NetBoxPorter.Tests.Support;

namespace AnWa.NetBoxPorter.Tests;

public sealed class ConnectionTesterTests
{
    private static readonly ConnectionProfile Profile = new("lab", new Uri("https://netbox.test"), "x", TokenScheme.V2);

    private static Task<ConnectionTestResult> Test(RecordedTransport transport, ConnectionProfile? profile = null) =>
        new ConnectionTester(new RecordedClientFactory(transport)).TestAsync(profile ?? Profile, TestContext.Current.CancellationToken);

    [Fact]
    public async Task SupportedVersionAndValidTokenIsOk()
    {
        var transport = new RecordedTransport()
            .WithFixture("api/status/", "status-4.7.json")
            .WithFixture("api/authentication-check/", "authentication-check.json");

        ConnectionTestResult result = await Test(transport);

        Assert.True(result.IsOk);
        Assert.Equal("porter", result.User?.Username);
        Assert.Empty(result.Warnings);
        Assert.Null(result.Error);
        Assert.Equal(["GET api/status/", "GET api/authentication-check/"], transport.Requests);
        Assert.True(transport.Disposed);
    }

    [Fact]
    public async Task OldVersionIsUnsupportedAndPluginsAreWarned()
    {
        var transport = new RecordedTransport()
            .WithFixture("api/status/", "status-4.4-plugins.json")
            .WithFixture("api/authentication-check/", "authentication-check.json");

        ConnectionTestResult result = await Test(transport);

        Assert.Equal(ConnectionTestOutcome.Unsupported, result.Outcome);
        Assert.Contains("4.5.0", result.Error, StringComparison.Ordinal);
        Assert.Contains(result.Warnings, w => w.Contains("netbox_bgp", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RejectedTokenIsAnAuthenticationFailure()
    {
        var transport = new RecordedTransport()
            .WithFixture("api/status/", "status-4.7.json")
            .With("api/authentication-check/", 403, """{"detail":"Invalid v2 token"}""");

        ConnectionTestResult result = await Test(transport);

        Assert.Equal(ConnectionTestOutcome.AuthenticationFailed, result.Outcome);
        Assert.NotNull(result.Status);
        Assert.Null(result.User);
    }

    [Fact]
    public async Task UnreachableServerIsAConnectionFailure()
    {
        var transport = new RecordedTransport().Throwing("api/status/", new NetBoxConnectionException("Keine Verbindung zu netbox.test"));

        ConnectionTestResult result = await Test(transport);

        Assert.Equal(ConnectionTestOutcome.ConnectionFailed, result.Outcome);
        Assert.Equal("Keine Verbindung zu netbox.test", result.Error);
    }

    [Fact]
    public async Task UndecryptableTokenIsAnAuthenticationFailure()
    {
        var factory = new ThrowingFactory(new SecretProtectionException("Der gespeicherte Token kann nicht entschlüsselt werden."));

        ConnectionTestResult result = await new ConnectionTester(factory).TestAsync(Profile, TestContext.Current.CancellationToken);

        Assert.Equal(ConnectionTestOutcome.AuthenticationFailed, result.Outcome);
    }

    [Fact]
    public async Task UserWithoutGroupsOrPermissionsIsWarned()
    {
        var transport = new RecordedTransport()
            .WithFixture("api/status/", "status-4.7.json")
            .With("api/authentication-check/", 200, """{"id":1,"username":"admin","groups":[],"permissions":[]}""");

        ConnectionTestResult result = await Test(transport);

        Assert.True(result.IsOk);
        Assert.Contains(result.Warnings, w => w.Contains("Superuser", StringComparison.Ordinal));
    }

    [Fact]
    public async Task InsecureProfileIsWarned()
    {
        var transport = new RecordedTransport()
            .WithFixture("api/status/", "status-4.7.json")
            .WithFixture("api/authentication-check/", "authentication-check.json");

        ConnectionTestResult result = await Test(transport, Profile with { BaseUrl = new Uri("http://netbox.test") });

        Assert.True(result.IsOk);
        Assert.Contains(result.Warnings, w => w.Contains("unverschlüsselt", StringComparison.Ordinal));
    }

    private sealed class ThrowingFactory(Exception exception) : INetBoxClientFactory
    {
        public NetBoxClient Create(ConnectionProfile profile) => throw exception;
    }
}
