using System.Text.Json;

using AnWa.NetBoxPorter.Cli;
using AnWa.NetBoxPorter.Core.Profiles;
using AnWa.NetBoxPorter.Tests.Support;

namespace AnWa.NetBoxPorter.Tests;

public sealed class CliTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly ProfileStore _store;
    private RecordedTransport _transport = new();

    public CliTests() => _store = new ProfileStore(_temp.File("settings.json"), new FakeSecretProtector());

    public void Dispose() => _temp.Dispose();

    private async Task<(int ExitCode, string Output, string Error)> RunWithInput(string stdin, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var host = new CliHost(_store, _ => new RecordedClientFactory(_transport), output, error, new StringReader(stdin), isInteractive: false);
        int exitCode = await CliApp.RunAsync(args, host);
        return (exitCode, output.ToString(), error.ToString());
    }

    private Task<(int ExitCode, string Output, string Error)> Run(params string[] args) => RunWithInput(string.Empty, args);

    [Fact]
    public async Task AddReadsTokenFromStdinAndNeverPrintsIt()
    {
        var (exitCode, output, error) = await RunWithInput(TestTokens.V2 + "\n",
            "profile", "add", "--name", "lab", "--url", "https://netbox.lab.local", "--token-stdin");

        Assert.Equal(ExitCodes.Ok, exitCode);
        Assert.Contains("lab", output, StringComparison.Ordinal);
        Assert.DoesNotContain(TestTokens.V2, output + error, StringComparison.Ordinal);
        Assert.Equal("lab", Assert.Single(_store.Load()).Name);
    }

    [Fact]
    public async Task AddWithTokenOptionWarnsAboutShellHistory()
    {
        var (exitCode, _, error) = await Run("profile", "add", "--name", "lab", "--url", "https://netbox.lab.local", "--token", TestTokens.Legacy);

        Assert.Equal(ExitCodes.Ok, exitCode);
        Assert.Contains("Verlauf", error, StringComparison.Ordinal);
        Assert.DoesNotContain(TestTokens.Legacy, error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AddWithoutTokenInNonInteractiveModeIsAUsageError()
    {
        var (exitCode, _, error) = await Run("profile", "add", "--name", "lab", "--url", "https://netbox.lab.local");

        Assert.Equal(ExitCodes.InvalidUsage, exitCode);
        Assert.Contains("--token-stdin", error, StringComparison.Ordinal);
        Assert.Empty(_store.Load());
    }

    [Fact]
    public async Task InvalidTokenIsAUsageError()
    {
        var (exitCode, _, _) = await RunWithInput("not-a-token\n", "profile", "add", "--name", "lab", "--url", "https://x.example", "--token-stdin");

        Assert.Equal(ExitCodes.InvalidUsage, exitCode);
    }

    [Fact]
    public async Task ListAsJsonContainsNoToken()
    {
        _store.Add(new ProfileDraft("lab", "https://netbox.lab.local", TimeoutSeconds: 45), TestTokens.V2);

        var (exitCode, output, _) = await Run("profile", "list", "--json");

        Assert.Equal(ExitCodes.Ok, exitCode);
        using JsonDocument document = JsonDocument.Parse(output);
        JsonElement profile = Assert.Single(document.RootElement.EnumerateArray());
        Assert.Equal("lab", profile.GetProperty("name").GetString());
        Assert.Equal("v2", profile.GetProperty("tokenScheme").GetString());
        Assert.Equal(45, profile.GetProperty("timeoutSeconds").GetInt32());
        Assert.DoesNotContain(TestTokens.V2, output, StringComparison.Ordinal);
        Assert.DoesNotContain("fake:", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EditChangesOnlyGivenValues()
    {
        _store.Add(new ProfileDraft("lab", "https://netbox.lab.local", TimeoutSeconds: 45), TestTokens.V2);

        var (exitCode, _, _) = await Run("profile", "edit", "lab", "--new-name", "lab2", "--skip-tls-verify", "true");

        Assert.Equal(ExitCodes.Ok, exitCode);
        ConnectionProfile profile = Assert.Single(_store.Load());
        Assert.Equal("lab2", profile.Name);
        Assert.True(profile.SkipCertificateValidation);
        Assert.Equal(45, profile.TimeoutSeconds);
        Assert.Equal("https://netbox.lab.local/", profile.BaseUrl.ToString());
    }

    [Fact]
    public async Task EditTimeoutZeroRestoresTheDefault()
    {
        _store.Add(new ProfileDraft("lab", "https://netbox.lab.local", TimeoutSeconds: 45), TestTokens.V2);

        await Run("profile", "edit", "lab", "--timeout", "0");

        Assert.Null(Assert.Single(_store.Load()).TimeoutSeconds);
    }

    [Fact]
    public async Task RemoveNeedsYesWhenNotInteractive()
    {
        _store.Add(new ProfileDraft("lab", "https://netbox.lab.local"), TestTokens.V2);

        var (refused, _, _) = await Run("profile", "remove", "lab");
        var (removed, _, _) = await Run("profile", "remove", "lab", "--yes");

        Assert.Equal(ExitCodes.InvalidUsage, refused);
        Assert.Equal(ExitCodes.Ok, removed);
        Assert.Empty(_store.Load());
    }

    [Fact]
    public async Task UnknownProfileIsAUsageError()
    {
        var (exitCode, _, error) = await Run("profile", "test", "missing");

        Assert.Equal(ExitCodes.InvalidUsage, exitCode);
        Assert.Contains("missing", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ParseErrorIsAUsageError()
    {
        var (exitCode, _, _) = await Run("profile", "add", "--unknown");

        Assert.Equal(ExitCodes.InvalidUsage, exitCode);
    }

    [Fact]
    public async Task SuccessfulTestReturnsOkAsJson()
    {
        _store.Add(new ProfileDraft("lab", "https://netbox.lab.local"), TestTokens.V2);
        _transport = new RecordedTransport()
            .WithFixture("api/status/", "status-4.7.json")
            .WithFixture("api/authentication-check/", "authentication-check.json");

        var (exitCode, output, _) = await Run("profile", "test", "lab", "--json");

        Assert.Equal(ExitCodes.Ok, exitCode);
        using JsonDocument document = JsonDocument.Parse(output);
        Assert.Equal("ok", document.RootElement.GetProperty("outcome").GetString());
        Assert.Equal("4.7.6", document.RootElement.GetProperty("netboxVersion").GetString());
        Assert.Equal("porter", document.RootElement.GetProperty("user").GetString());
    }

    [Fact]
    public async Task FailedTestReturnsConnectionExitCode()
    {
        _store.Add(new ProfileDraft("lab", "https://netbox.lab.local"), TestTokens.V2);
        _transport = new RecordedTransport().With("api/status/", 401, """{"detail":"Invalid v2 token"}""");

        var (exitCode, output, error) = await Run("profile", "test", "lab");

        Assert.Equal(ExitCodes.ConnectionFailed, exitCode);
        Assert.Contains("Invalid v2 token", output + error, StringComparison.Ordinal);
    }
}
