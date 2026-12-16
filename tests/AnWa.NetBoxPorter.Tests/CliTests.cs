using System.Text.Json;

using AnWa.NetBoxPorter.Cli;
using AnWa.NetBoxPorter.Core.Export;
using AnWa.NetBoxPorter.Core.Profiles;
using AnWa.NetBoxPorter.Core.Schema;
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
        var host = new CliHost(_store, _ => new RecordedClientFactory(_transport), output, error, new StringReader(stdin), isInteractive: false,
            new SchemaCache(_temp.File("schema-cache")));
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

    private void AddLabProfile() =>
        _store.Add(new ProfileDraft("lab", "https://netbox.test"), TestTokens.V2);

    private RecordedTransport SchemaServer() => new RecordedTransport()
        .WithFixture("api/status/", "status-4.7.json")
        .WithFixture("api/schema/?format=json", SchemaFixture.File);

    private static string SitesQuery() =>
        Exporter.BuildQuery(SchemaFixture.Catalog.Find("dcim.sites")!, new ExportRequest(["dcim.sites"], [ExportFilter.Parse("status=active")]), 0);

    [Fact]
    public async Task EndpointsListsTheCatalogAsJson()
    {
        AddLabProfile();
        _transport = SchemaServer();

        var (exitCode, output, _) = await Run("endpoints", "--profile", "lab", "--app", "dcim", "--json");

        Assert.Equal(ExitCodes.Ok, exitCode);
        using JsonDocument json = JsonDocument.Parse(output);
        string[] endpoints = json.RootElement.GetProperty("endpoints").EnumerateArray().Select(e => e.GetProperty("endpoint").GetString()!).ToArray();
        Assert.Contains("dcim.sites", endpoints);
        Assert.DoesNotContain("ipam.vrfs", endpoints);
        Assert.False(json.RootElement.GetProperty("schemaFromCache").GetBoolean());
    }

    [Fact]
    public async Task EndpointsWithUnknownAppIsAUsageError()
    {
        AddLabProfile();
        _transport = SchemaServer();

        var (exitCode, _, error) = await Run("endpoints", "--profile", "lab", "--app", "nothing");

        Assert.Equal(ExitCodes.InvalidUsage, exitCode);
        Assert.Contains("nothing", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExportWritesTheSelectedObjects()
    {
        AddLabProfile();
        _transport = SchemaServer().With(SitesQuery(), 200,
            """{"count": 1, "results": [{"id": 4, "url": "https://netbox.test/api/dcim/sites/4/", "name": "HQ", "slug": "hq", "status": {"value": "active", "label": "Active"}, "tags": []}]}""");
        string file = _temp.File("sites.yaml");

        var (exitCode, output, error) = await Run("export", "-p", "lab", "-s", "dcim.sites", "-f", "status=active", "-o", file, "--json");

        Assert.Equal(ExitCodes.Ok, exitCode);
        Assert.Empty(error);
        using JsonDocument json = JsonDocument.Parse(output);
        Assert.Equal(1, json.RootElement.GetProperty("total").GetInt32());
        Assert.Equal("yaml", json.RootElement.GetProperty("format").GetString());
        ExportDocument document = ExportFileWriter.Read(file);
        Assert.Equal("hq", document.Objects["dcim.site"][0]["slug"]!.GetValue<string>());
        Assert.Equal(["status=active"], document.Header.Filters);
        Assert.DoesNotContain(TestTokens.V2, File.ReadAllText(file), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExportWithDependenciesMarksTheFile()
    {
        AddLabProfile();
        _transport = SchemaServer().With(SitesQuery(), 200,
            """{"count": 1, "results": [{"id": 4, "name": "HQ", "slug": "hq", "status": {"value": "active", "label": "Active"}, "tags": []}]}""");
        string file = _temp.File("sites.json");

        var (exitCode, output, _) = await Run("export", "-p", "lab", "-s", "dcim.sites", "-f", "status=active", "--with-dependencies", "-o", file, "--json");

        Assert.Equal(ExitCodes.Ok, exitCode);
        using JsonDocument json = JsonDocument.Parse(output);
        Assert.Equal(JsonValueKind.Object, json.RootElement.GetProperty("dependencies").ValueKind);
        Assert.True(ExportFileWriter.Read(file).Header.WithDependencies);
    }

    private string ImportFile(string objects)
    {
        string file = _temp.File("import.json");
        File.WriteAllText(file, $$"""
            {"format": "anwa-netboxporter", "formatVersion": 1, "tool": {"name": "AnWa NetBoxPorter", "version": "0.4.0"},
             "source": {"profile": "prod", "netboxVersion": "4.7.7"}, "exportedAt": "2026-12-16T10:00:00+01:00",
             "selection": [], "filters": [], "objects": {{objects}}}
            """);
        return file;
    }

    [Fact]
    public async Task ImportPlansWithoutWriting()
    {
        AddLabProfile();
        _transport = SchemaServer().With(ImportPlannerTests.Lookup("extras.tags", "slug", "core"), 200,
            """{"count": 1, "results": [{"id": 1, "name": "Core", "slug": "core", "color": "ff0000"}]}""");
        string file = ImportFile("""{"extras.tag": [{"$id": 7, "name": "Core", "slug": "core", "color": "00ff00"}]}""");

        var (exitCode, output, _) = await Run("import", "-p", "lab", "-i", file, "--details");

        Assert.Equal(ExitCodes.Ok, exitCode);
        Assert.Contains("color: ff0000 → 00ff00", output, StringComparison.Ordinal);
        Assert.Contains("Nur ein Plan", output, StringComparison.Ordinal);
        Assert.DoesNotContain(_transport.Requests, r => !r.StartsWith("GET ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ImportPlanWithErrorsHasItsExitCode()
    {
        AddLabProfile();
        _transport = SchemaServer()
            .With(ImportPlannerTests.Lookup("dcim.regions", "slug", "asia"), 200, """{"count": 0, "results": []}""")
            .With(ImportPlannerTests.Lookup("dcim.sites", "slug", "hq"), 200, """{"count": 0, "results": []}""");
        string file = ImportFile("""
            {"dcim.site": [{"$id": 4, "name": "HQ", "slug": "hq", "status": "active",
                            "region": {"$ref": "dcim.region", "$id": 9, "$display": "Asia", "parent": null, "slug": "asia"}}]}
            """);

        var (exitCode, output, _) = await Run("import", "-p", "lab", "-i", file, "--mode", "create-only", "--json");

        Assert.Equal(ExitCodes.PlanHasErrors, exitCode);
        using JsonDocument json = JsonDocument.Parse(output);
        Assert.Equal("create-only", json.RootElement.GetProperty("mode").GetString());
        Assert.Equal(1, json.RootElement.GetProperty("counts").GetProperty("error").GetInt32());
        JsonElement entry = json.RootElement.GetProperty("entries")[0];
        Assert.Equal("error", entry.GetProperty("action").GetString());
        Assert.Contains("asia", entry.GetProperty("messages")[0].GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ImportApplyWithoutYesIsRefusedInScripts()
    {
        AddLabProfile();
        _transport = SchemaServer();

        var (exitCode, _, error) = await Run("import", "-p", "lab", "-i", ImportFile("{}"), "--apply");

        Assert.Equal(ExitCodes.InvalidUsage, exitCode);
        Assert.Contains("--yes", error, StringComparison.Ordinal);
        Assert.Empty(_transport.Writes);
    }

    [Fact]
    public async Task ImportApplyWritesThePlan()
    {
        AddLabProfile();
        _transport = SchemaServer()
            .With(ImportPlannerTests.Lookup("extras.tags", "slug", "core"), 200,
                """{"count": 1, "results": [{"id": 1, "name": "Core", "slug": "core", "color": "ff0000"}]}""")
            .With(HttpMethod.Patch, "api/extras/tags/1/", 200, """{"id": 1}""");
        string file = ImportFile("""{"extras.tag": [{"$id": 7, "name": "Core", "slug": "core", "color": "00ff00"}]}""");

        var (exitCode, output, _) = await Run("import", "-p", "lab", "-i", file, "--apply", "--yes", "--json");

        Assert.Equal(ExitCodes.Ok, exitCode);
        Assert.Equal(["""PATCH api/extras/tags/1/ {"color":"00ff00"}"""], _transport.Writes);
        using JsonDocument json = JsonDocument.Parse(output);
        Assert.True(json.RootElement.GetProperty("applied").GetBoolean());
        JsonElement result = json.RootElement.GetProperty("result");
        Assert.Equal(1, result.GetProperty("counts").GetProperty("updated").GetInt32());
        Assert.Equal("updated", result.GetProperty("entries")[0].GetProperty("outcome").GetString());
    }

    [Fact]
    public async Task ImportApplyWritesTheResultLog()
    {
        AddLabProfile();
        _transport = SchemaServer()
            .With(ImportPlannerTests.Lookup("extras.tags", "slug", "core"), 200,
                """{"count": 1, "results": [{"id": 1, "name": "Core", "slug": "core", "color": "ff0000"}]}""")
            .With(HttpMethod.Patch, "api/extras/tags/1/", 200, """{"id": 1}""");
        string file = ImportFile("""{"extras.tag": [{"$id": 7, "name": "Core", "slug": "core", "color": "00ff00"}]}""");
        string logFile = _temp.File("logs/result.json");

        var (exitCode, output, _) = await Run("import", "-p", "lab", "-i", file, "--apply", "--yes", "--log", logFile);

        Assert.Equal(ExitCodes.Ok, exitCode);
        Assert.Contains("1 Schreibanfrage.", output, StringComparison.Ordinal);
        using JsonDocument log = JsonDocument.Parse(File.ReadAllText(logFile));
        Assert.Equal("anwa-netboxporter-result", log.RootElement.GetProperty("format").GetString());
        Assert.Equal("lab", log.RootElement.GetProperty("target").GetProperty("profile").GetString());
        JsonElement entry = log.RootElement.GetProperty("entries")[0];
        Assert.Equal("update", entry.GetProperty("planned").GetString());
        Assert.Equal("updated", entry.GetProperty("outcome").GetString());
        Assert.Equal("color", entry.GetProperty("changes")[0].GetProperty("field").GetString());
        Assert.DoesNotContain("netbox.test", File.ReadAllText(logFile), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--log", "x.json")]
    [InlineData("--apply", "--yes", "--batch-size", "0")]
    [InlineData("--apply", "--yes", "--batch-size", "1001")]
    public async Task ImportRefusesInvalidApplyOptions(params string[] options)
    {
        AddLabProfile();
        _transport = SchemaServer();

        var (exitCode, _, _) = await Run(["import", "-p", "lab", "-i", ImportFile("{}"), .. options]);

        Assert.Equal(ExitCodes.InvalidUsage, exitCode);
        Assert.Empty(_transport.Writes);
    }

    [Fact]
    public async Task ImportApplyFailuresHaveTheirExitCode()
    {
        AddLabProfile();
        _transport = SchemaServer()
            .With(ImportPlannerTests.Lookup("extras.tags", "slug", "core"), 200, """{"count": 0, "results": []}""")
            .With(HttpMethod.Post, "api/extras/tags/", 403, """{"detail": "You do not have permission to perform this action."}""");
        string file = ImportFile("""{"extras.tag": [{"$id": 7, "name": "Core", "slug": "core", "color": "00ff00"}]}""");

        var (exitCode, output, _) = await Run("import", "-p", "lab", "-i", file, "--apply", "--yes");

        Assert.Equal(ExitCodes.ApplyFailed, exitCode);
        Assert.Contains("permission", output, StringComparison.Ordinal);
        Assert.Contains("0 angelegt, 0 geändert, 1 fehlgeschlagen", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ImportApplyRefusesAPlanWithErrors()
    {
        AddLabProfile();
        _transport = SchemaServer()
            .With(ImportPlannerTests.Lookup("dcim.regions", "slug", "asia"), 200, """{"count": 0, "results": []}""")
            .With(ImportPlannerTests.Lookup("dcim.sites", "slug", "hq"), 200, """{"count": 0, "results": []}""");
        string file = ImportFile("""
            {"dcim.site": [{"$id": 4, "name": "HQ", "slug": "hq", "status": "active",
                            "region": {"$ref": "dcim.region", "$id": 9, "$display": "Asia", "parent": null, "slug": "asia"}}]}
            """);

        var (exitCode, _, error) = await Run("import", "-p", "lab", "-i", file, "--apply", "--yes");

        Assert.Equal(ExitCodes.PlanHasErrors, exitCode);
        Assert.Contains("--skip-errors", error, StringComparison.Ordinal);
        Assert.Empty(_transport.Writes);
    }

    [Fact]
    public async Task ImportRefusesAnUnknownMode()
    {
        AddLabProfile();
        _transport = SchemaServer();

        var (exitCode, _, _) = await Run("import", "-p", "lab", "-i", ImportFile("{}"), "--mode", "replace");

        Assert.Equal(ExitCodes.InvalidUsage, exitCode);
    }

    [Theory]
    [InlineData("--select", "dcim.nothing")]
    [InlineData("--filter", "nothing=1")]
    [InlineData("--filter", "no-equals-sign")]
    [InlineData("--format", "json")]
    public async Task ExportRefusesInvalidInputWithUsageError(string option, string value)
    {
        AddLabProfile();
        _transport = SchemaServer();
        string file = _temp.File("out.yaml");
        List<string> args = ["export", "-p", "lab", "-o", file];
        if (option != "--select")
        {
            args.AddRange(["-s", "dcim.sites"]);
        }

        args.AddRange([option, value]);

        var (exitCode, _, error) = await Run([.. args]);

        Assert.Equal(ExitCodes.InvalidUsage, exitCode);
        Assert.NotEmpty(error);
        Assert.False(File.Exists(file));
    }

    [Fact]
    public async Task ExportWithUnreachableServerIsAConnectionError()
    {
        AddLabProfile();
        _transport = new RecordedTransport().Throwing("api/status/", new AnWa.NetBoxPorter.Core.Api.NetBoxConnectionException("Keine Verbindung."));

        var (exitCode, _, error) = await Run("export", "-p", "lab", "-s", "dcim", "-o", _temp.File("x.json"));

        Assert.Equal(ExitCodes.ConnectionFailed, exitCode);
        Assert.Contains("Keine Verbindung", error, StringComparison.Ordinal);
    }
}
