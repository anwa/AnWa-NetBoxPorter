using AnWa.NetBoxPorter.Core.Api;
using AnWa.NetBoxPorter.Core.Export;
using AnWa.NetBoxPorter.Core.Profiles;
using AnWa.NetBoxPorter.Core.Schema;
using AnWa.NetBoxPorter.Tests.Support;

namespace AnWa.NetBoxPorter.Tests;

/// <summary>
/// Tests against a real NetBox instance. They run only when <c>NETBOXPORTER_IT_PROFILE</c> names a profile of the
/// user's settings file; otherwise they are skipped. They only read from the instance.
/// </summary>
public sealed class IntegrationTests : IDisposable
{
    private const string Variable = "NETBOXPORTER_IT_PROFILE";
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    private static (ProfileStore Store, ConnectionProfile Profile) Profile()
    {
        string? name = Environment.GetEnvironmentVariable(Variable);
        Assert.SkipWhen(string.IsNullOrWhiteSpace(name), $"{Variable} is not set.");
        ProfileStore store = ProfileStore.CreateDefault();
        return (store, store.Get(name!));
    }

    [Fact]
    public async Task LoadsTheSchemaAndExportsSitesAndTags()
    {
        (ProfileStore store, ConnectionProfile profile) = Profile();
        using NetBoxClient client = new NetBoxClientFactory(store).Create(profile);
        var cache = new SchemaCache(_temp.File("cache"));
        CancellationToken cancellation = TestContext.Current.CancellationToken;

        SchemaLoadResult loaded = await cache.LoadAsync(client, refresh: false, cancellation);
        ExportDocument document = await new Exporter(client, loaded.Catalog).ExportAsync(
            new ExportRequest(["dcim.sites", "extras.tags"], [], PageSize: 2), profile.Name, "test", cancellationToken: cancellation);
        string file = _temp.File("export.yaml");
        ExportFileWriter.Write(document, file, ExportFormat.Yaml);
        ExportDocument read = ExportFileWriter.Read(file);

        Assert.Contains(loaded.Catalog.Types, t => t.Endpoint == "dcim.devices");
        Assert.DoesNotContain(loaded.Catalog.Types, t => t.Endpoint == "users.tokens");
        Assert.Equal(document.ObjectCount, read.ObjectCount);
        Assert.All(read.Objects["dcim.site"], site => Assert.NotNull(site["slug"]));
        string text = await File.ReadAllTextAsync(file, cancellation);
        Assert.DoesNotContain("/api/", text, StringComparison.Ordinal);
        Assert.DoesNotContain(store.UnprotectToken(profile).Value, text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExportsDevicesWithDependenciesAndKeyedReferences()
    {
        (ProfileStore store, ConnectionProfile profile) = Profile();
        using NetBoxClient client = new NetBoxClientFactory(store).Create(profile);
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        SchemaLoadResult loaded = await new SchemaCache(_temp.File("cache")).LoadAsync(client, refresh: false, cancellation);

        ExportDocument document = await new Exporter(client, loaded.Catalog).ExportAsync(
            new ExportRequest(["dcim.devices"], [], WithDependencies: true), profile.Name, "test", cancellationToken: cancellation);

        Assert.SkipWhen(document.Objects["dcim.device"].Count == 0, "The instance has no devices.");
        Assert.Contains("dcim.site", document.Objects.Keys);
        Assert.Contains("dcim.devicetype", document.Objects.Keys);
        Assert.DoesNotContain(document.Objects.Keys, k => k.StartsWith("users.", StringComparison.Ordinal));
        foreach (System.Text.Json.Nodes.JsonObject device in document.Objects["dcim.device"])
        {
            Assert.NotNull(device["site"]!["slug"]);
            Assert.NotNull(device["device_type"]!["manufacturer"]!["slug"]);
        }
    }

    [Fact]
    public async Task PlanOfAnExportIntoItsOwnSourceChangesNothing()
    {
        (ProfileStore store, ConnectionProfile profile) = Profile();
        using NetBoxClient client = new NetBoxClientFactory(store).Create(profile);
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        SchemaLoadResult loaded = await new SchemaCache(_temp.File("cache")).LoadAsync(client, refresh: false, cancellation);
        ExportDocument document = await new Exporter(client, loaded.Catalog).ExportAsync(
            new ExportRequest(["dcim.sites", "dcim.devices", "extras.tags"], [], WithDependencies: true), profile.Name, "test", cancellationToken: cancellation);
        string file = _temp.File("roundtrip.yaml");
        ExportFileWriter.Write(document, file, ExportFormat.Yaml);

        AnWa.NetBoxPorter.Core.Import.ImportPlan plan = await new AnWa.NetBoxPorter.Core.Import.ImportPlanner(client, loaded.Catalog)
            .PlanAsync(AnWa.NetBoxPorter.Core.Import.ImportSource.Load([file]), AnWa.NetBoxPorter.Core.Import.ImportMode.Upsert, cancellationToken: cancellation);

        Assert.Equal(document.ObjectCount, plan.Entries.Count);
        Assert.All(plan.Entries, e => Assert.True(e.Action == AnWa.NetBoxPorter.Core.Import.PlanAction.Unchanged,
            $"{e.Type} {e.Label}: {e.Action} {AnWa.NetBoxPorter.Core.Import.PlanText.Details(e)}"));
    }

    [Fact]
    public async Task ApplyWritesTheImportAndAPlanAfterwardsFindsNothingToDo()
    {
        (ProfileStore store, ConnectionProfile profile) = Profile();
        using NetBoxClient client = new NetBoxClientFactory(store).Create(profile);
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        SchemaLoadResult loaded = await new SchemaCache(_temp.File("cache")).LoadAsync(client, refresh: false, cancellation);
        string stamp = DateTimeOffset.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
        string file = _temp.File("apply.json");
        File.WriteAllText(file, $$$"""
            {"format": "anwa-netboxporter", "formatVersion": 1, "tool": {"name": "AnWa NetBoxPorter", "version": "0.5.0"},
             "source": {"profile": "integration-test", "netboxVersion": "4.7.7"}, "exportedAt": "2026-12-16T12:00:00+01:00",
             "selection": [], "filters": [],
             "objects": {
               "extras.tag": [{"$id": 1, "name": "porter-it", "slug": "porter-it", "color": "9e9e9e", "description": "{{{stamp}}}"}],
               "dcim.site": [{"$id": 1, "name": "Porter IT", "slug": "porter-it", "status": "active", "description": "{{{stamp}}}", "tags": ["porter-it"]}]
             }
            }
            """);
        var importSet = AnWa.NetBoxPorter.Core.Import.ImportSource.Load([file]);
        var planner = new AnWa.NetBoxPorter.Core.Import.ImportPlanner(client, loaded.Catalog);

        var plan = await planner.PlanAsync(importSet, AnWa.NetBoxPorter.Core.Import.ImportMode.Upsert, cancellationToken: cancellation);
        Assert.False(plan.HasErrors);
        var result = await new AnWa.NetBoxPorter.Core.Import.ImportApplier(client, loaded.Catalog).ApplyAsync(plan, cancellationToken: cancellation);
        Assert.False(result.HasFailures, string.Join("; ", result.Entries.SelectMany(e => e.Messages)));

        var again = await planner.PlanAsync(AnWa.NetBoxPorter.Core.Import.ImportSource.Load([file]), AnWa.NetBoxPorter.Core.Import.ImportMode.Upsert, cancellationToken: cancellation);
        Assert.All(again.Entries, e => Assert.Equal(AnWa.NetBoxPorter.Core.Import.PlanAction.Unchanged, e.Action));
    }
}
