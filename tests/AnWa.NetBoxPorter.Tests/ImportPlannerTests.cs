using System.Text.Json.Nodes;

using AnWa.NetBoxPorter.Core.Api;
using AnWa.NetBoxPorter.Core.Export;
using AnWa.NetBoxPorter.Core.Import;
using AnWa.NetBoxPorter.Core.Schema;
using AnWa.NetBoxPorter.Tests.Support;

namespace AnWa.NetBoxPorter.Tests;

public sealed class ImportPlannerTests
{
    private const string Api = "https://netbox.test/api/";
    private static SchemaCatalog Catalog => SchemaFixture.Catalog;

    internal static string Lookup(string endpoint, string field, params string[] values)
    {
        ObjectTypeInfo type = Catalog.Find(endpoint)!;
        return Exporter.BuildQuery(type, new ExportRequest([type.Endpoint], values.Select(v => new ExportFilter(type.Endpoint, field, v)).ToList()), 0);
    }

    private static string Results(params string[] items) => $"{{\"count\": {items.Length}, \"results\": [{string.Join(",", items)}]}}";

    private const string TargetTag = """{"id": 1, "url": "https://netbox.test/api/extras/tags/1/", "name": "Core", "slug": "core", "color": "ff0000"}""";

    private const string TargetSite = """
        {"id": 40, "name": "HQ", "slug": "hq", "status": {"value": "planned", "label": "Planned"}, "region": null,
         "tags": [{"id": 1, "url": "https://netbox.test/api/extras/tags/1/", "display": "Core", "name": "Core", "slug": "core", "color": "ff0000"}]}
        """;

    private static JsonObject Tag() => JsonNode.Parse("""{"$id": 1, "name": "Core", "slug": "core", "color": "ff0000"}""")!.AsObject();

    private static JsonObject Region(string slug = "europe", long id = 3) =>
        JsonNode.Parse($$"""{"$id": {{id}}, "name": "Europe", "slug": "{{slug}}", "parent": null}""")!.AsObject();

    private static JsonObject Site(long id = 4, string regionSlug = "europe", long regionId = 3) => JsonNode.Parse($$"""
        {"$id": {{id}}, "name": "HQ", "slug": "hq", "status": "active",
         "region": {"$ref": "dcim.region", "$id": {{regionId}}, "$display": "Europe", "parent": null, "slug": "{{regionSlug}}"},
         "tags": ["core"]}
        """)!.AsObject();

    private static ImportSet Set(params (string Type, JsonObject Item)[] objects)
    {
        var set = new ImportSet();
        foreach ((string type, JsonObject item) in objects)
        {
            if (!set.Objects.TryGetValue(type, out List<JsonObject>? list))
            {
                list = [];
                set.Objects[type] = list;
            }

            list.Add(item);
        }

        return set;
    }

    private static async Task<ImportPlan> Plan(RecordedTransport transport, ImportSet set, ImportMode mode = ImportMode.Upsert)
    {
        using var client = new NetBoxClient(transport);
        return await new ImportPlanner(client, Catalog).PlanAsync(set, mode, cancellationToken: TestContext.Current.CancellationToken);
    }

    private static PlanEntry Entry(ImportPlan plan, string type) => plan.Entries.Single(e => e.Type == type);

    private static RecordedTransport Target(string regions = "") => new RecordedTransport()
        .With(Lookup("extras.tags", "slug", "core"), 200, Results(TargetTag))
        .With(Lookup("dcim.regions", "slug", "europe"), 200, regions.Length == 0 ? Results() : Results(regions))
        .With(Lookup("dcim.sites", "slug", "hq"), 200, Results(TargetSite));

    [Fact]
    public async Task PlansCreatesUpdatesAndUnchangedObjectsInDependencyOrder()
    {
        ImportPlan plan = await Plan(Target(), Set(("extras.tag", Tag()), ("dcim.region", Region()), ("dcim.site", Site())));

        PlanEntry region = Entry(plan, "dcim.region");
        PlanEntry site = Entry(plan, "dcim.site");
        Assert.Equal(PlanAction.Create, region.Action);
        Assert.Equal(PlanAction.Update, site.Action);
        Assert.Equal(40, site.TargetId);
        Assert.Equal(PlanAction.Unchanged, Entry(plan, "extras.tag").Action);
        Assert.Equal(["region", "status"], site.Changes.Select(c => c.Field).Order(StringComparer.Ordinal));
        Assert.Equal("planned", site.Changes.Single(c => c.Field == "status").Old!.GetValue<string>());
        Assert.True(region.Step > 0 && site.Step > region.Step);
        Assert.Equal([region, site], plan.Entries.Take(2));
        Assert.False(plan.HasErrors);
    }

    [Fact]
    public async Task ComparesListsWithoutOrderAndNumbersByValue()
    {
        RecordedTransport transport = new RecordedTransport()
            .With(Lookup("extras.tags", "slug", "core"), 200, Results(
                """{"id": 1, "name": "Core", "slug": "core", "color": "ff0000", "weight": 1000.0, "object_types": ["dcim.site", "dcim.device"]}"""));
        JsonObject tag = JsonNode.Parse("""{"$id": 1, "name": "Core", "slug": "core", "color": "ff0000", "weight": 1000, "object_types": ["dcim.device", "dcim.site"]}""")!.AsObject();

        ImportPlan plan = await Plan(transport, Set(("extras.tag", tag)));

        Assert.Equal(PlanAction.Unchanged, Entry(plan, "extras.tag").Action);
    }

    [Fact]
    public async Task ReferencesOutsideTheImportMustExistInTheTarget()
    {
        RecordedTransport transport = new RecordedTransport()
            .With(Lookup("dcim.regions", "slug", "asia"), 200, Results())
            .With(Lookup("dcim.sites", "slug", "hq"), 200, Results(TargetSite))
            .With(Lookup("extras.tags", "slug", "core"), 200, Results(TargetTag));

        ImportPlan plan = await Plan(transport, Set(("dcim.site", Site(regionSlug: "asia", regionId: 9))));

        PlanEntry site = Entry(plan, "dcim.site");
        Assert.Equal(PlanAction.Error, site.Action);
        Assert.Contains(site.Messages, m => m.Contains("dcim.region „asia“ fehlt im Ziel und im Import", StringComparison.Ordinal));
        Assert.True(plan.HasErrors);
        Assert.Equal(0, site.Step);
    }

    [Fact]
    public async Task CreateOnlySkipsExistingObjectsWithoutCheckingTheirReferences()
    {
        RecordedTransport transport = new RecordedTransport()
            .With(Lookup("dcim.regions", "slug", "asia"), 200, Results())
            .With(Lookup("dcim.sites", "slug", "hq"), 200, Results(TargetSite))
            .With(Lookup("extras.tags", "slug", "core"), 200, Results(TargetTag));

        ImportPlan plan = await Plan(transport, Set(("dcim.site", Site(regionSlug: "asia", regionId: 9))), ImportMode.CreateOnly);

        PlanEntry site = Entry(plan, "dcim.site");
        Assert.Equal(PlanAction.Skip, site.Action);
        Assert.Equal(40, site.TargetId);
        Assert.False(plan.HasErrors);
    }

    [Fact]
    public async Task UpdateOnlyReportsReferencesToObjectsThatAreNotCreated()
    {
        ImportPlan plan = await Plan(Target(), Set(("extras.tag", Tag()), ("dcim.region", Region()), ("dcim.site", Site())), ImportMode.UpdateOnly);

        Assert.Equal(PlanAction.Skip, Entry(plan, "dcim.region").Action);
        PlanEntry site = Entry(plan, "dcim.site");
        Assert.Equal(PlanAction.Error, site.Action);
        Assert.Contains(site.Messages, m => m.Contains("wird nicht angelegt (Modus update-only)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ErrorsPassOnToDependentObjects()
    {
        // The region refers to a parent that exists nowhere; the site depends on the region.
        JsonObject region = Region();
        region["parent"] = JsonNode.Parse("""{"$ref": "dcim.region", "$id": 99, "$display": "World", "parent": null, "slug": "world"}""");
        RecordedTransport transport = Target()
            .With(Lookup("dcim.regions", "slug", "europe", "world"), 200, Results());

        ImportPlan plan = await Plan(transport, Set(("extras.tag", Tag()), ("dcim.region", region), ("dcim.site", Site())));

        Assert.Equal(PlanAction.Error, Entry(plan, "dcim.region").Action);
        PlanEntry site = Entry(plan, "dcim.site");
        Assert.Equal(PlanAction.Error, site.Action);
        Assert.Contains(site.Messages, m => m.Contains("hängt von dcim.region", StringComparison.Ordinal));
    }

    [Fact]
    public async Task KeysThatAreNotUniqueAreErrors()
    {
        RecordedTransport transport = new RecordedTransport()
            .With(Lookup("extras.tags", "slug", "core"), 200, Results(TargetTag, TargetTag.Replace("\"id\": 1", "\"id\": 2", StringComparison.Ordinal)));

        ImportPlan plan = await Plan(transport, Set(("extras.tag", Tag())));

        Assert.Contains("IDs 1, 2", Assert.Single(Entry(plan, "extras.tag").Messages), StringComparison.Ordinal);
    }

    [Fact]
    public async Task DuplicateKeysInTheImportAreErrors()
    {
        JsonObject second = Tag();
        second["$id"] = 2;
        RecordedTransport transport = new RecordedTransport().With(Lookup("extras.tags", "slug", "core"), 200, Results());

        ImportPlan plan = await Plan(transport, Set(("extras.tag", Tag()), ("extras.tag", second)));

        Assert.All(plan.Entries, e => Assert.Equal(PlanAction.Error, e.Action));
        Assert.Contains("mehrfach", plan.Entries[0].Messages[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnknownTypesAndFieldsAreReported()
    {
        JsonObject tag = Tag();
        tag["future_field"] = "x";
        RecordedTransport transport = new RecordedTransport().With(Lookup("extras.tags", "slug", "core"), 200, Results(TargetTag));

        ImportPlan plan = await Plan(transport, Set(("extras.tag", tag), ("plugins.widget", JsonNode.Parse("""{"$id": 1, "name": "w"}""")!.AsObject())));

        Assert.Equal(PlanAction.Unchanged, Entry(plan, "extras.tag").Action);
        Assert.Equal(PlanAction.Error, Entry(plan, "plugins.widget").Action);
        Assert.Contains("extras.tag.future_field", Assert.Single(plan.Warnings), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CustomFieldsAreComparedPerField()
    {
        RecordedTransport sites = new RecordedTransport()
            .With(Lookup("dcim.sites", "slug", "hq"), 200, Results(
                """{"id": 40, "name": "HQ", "slug": "hq", "status": {"value": "active"}, "region": null, "tags": [], "custom_fields": {"cost": "1", "owner": "a"}}"""));
        JsonObject site = JsonNode.Parse("""{"$id": 4, "name": "HQ", "slug": "hq", "status": "active", "region": null, "tags": [], "custom_fields": {"cost": "2"}}""")!.AsObject();

        ImportPlan plan = await Plan(sites, Set(("dcim.site", site)));

        FieldChange change = Assert.Single(Entry(plan, "dcim.site").Changes);
        Assert.Equal("custom_fields.cost", change.Field);
        Assert.Equal("custom_fields.cost: 1 → 2", PlanText.Change(change));
    }
}
