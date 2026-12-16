using System.Text.Json.Nodes;

using AnWa.NetBoxPorter.Core.Api;
using AnWa.NetBoxPorter.Core.Import;
using AnWa.NetBoxPorter.Tests.Support;

namespace AnWa.NetBoxPorter.Tests;

public sealed class ImportApplierTests
{
    private static string Lookup(string type, string field, params string[] values) => ImportPlannerTests.Lookup(type, field, values);

    private static string Results(params string[] items) => $"{{\"count\": {items.Length}, \"results\": [{string.Join(",", items)}]}}";

    private const string TargetSite = """{"id": 40, "name": "HQ", "slug": "hq", "status": {"value": "planned"}, "region": null, "tags": []}""";

    private static JsonObject Json(string text) => JsonNode.Parse(text)!.AsObject();

    private static ImportSet Set(params (string Type, string Item)[] objects)
    {
        var set = new ImportSet();
        foreach ((string type, string item) in objects)
        {
            if (!set.Objects.TryGetValue(type, out List<JsonObject>? list))
            {
                list = [];
                set.Objects[type] = list;
            }

            list.Add(Json(item));
        }

        return set;
    }

    private static async Task<ImportResult> Import(RecordedTransport transport, ImportSet set, bool skipErrors = false, int batchSize = ImportApplier.DefaultBatchSize)
    {
        using var client = new NetBoxClient(transport);
        CancellationToken token = TestContext.Current.CancellationToken;
        ImportPlan plan = await new ImportPlanner(client, SchemaFixture.Catalog).PlanAsync(set, ImportMode.Upsert, cancellationToken: token);
        return await new ImportApplier(client, SchemaFixture.Catalog).ApplyAsync(plan, skipErrors, cancellationToken: token, batchSize: batchSize);
    }

    private static string RegionJson(long id, string slug, string? parent = null) => parent is null
        ? $$"""{"$id": {{id}}, "name": "{{slug}}", "slug": "{{slug}}", "parent": null}"""
        : $$$"""{"$id": {{{id}}}, "name": "{{{slug}}}", "slug": "{{{slug}}}", "parent": {"$ref": "dcim.region", "$id": 1, "parent": null, "slug": "{{{parent}}}"}}""";

    private static RecordedTransport NoRegions(params string[] slugs) =>
        new RecordedTransport().With(Lookup("dcim.region", "slug", slugs), 200, Results());

    /// <summary>Answers a POST of one region or of a list with IDs from 100 on; slugs in <paramref name="rejected"/> are refused.</summary>
    private static Func<string, NetBoxResponse> CreateRegions(params string[] rejected)
    {
        int next = 100;
        return body =>
        {
            JsonNode node = JsonNode.Parse(body)!;
            List<JsonObject> items = node is JsonArray list ? list.Select(i => i!.AsObject()).ToList() : [node.AsObject()];
            if (items.Any(i => rejected.Contains(i["slug"]!.GetValue<string>())))
            {
                return new NetBoxResponse(400, """{"slug": ["rejected"]}""");
            }

            JsonNode[] created = items.Select(_ => (JsonNode)new JsonObject { ["id"] = next++ }).ToArray();
            return new NetBoxResponse(201, node is JsonArray ? new JsonArray(created).ToJsonString() : created[0].ToJsonString());
        };
    }

    private static async Task<(ImportPlan Plan, NetBoxClient Client)> Plan(RecordedTransport transport, ImportSet set)
    {
        var client = new NetBoxClient(transport);
        return (await new ImportPlanner(client, SchemaFixture.Catalog).PlanAsync(set, ImportMode.Upsert, cancellationToken: TestContext.Current.CancellationToken), client);
    }

    private static ImportSet ParentAndChildren() =>
        Set(("dcim.region", RegionJson(1, "a")), ("dcim.region", RegionJson(2, "b", "a")), ("dcim.region", RegionJson(3, "c", "a")));

    [Fact]
    public async Task ASelectionKeepsNewObjectsTogetherWithWhatTheyNeed()
    {
        (ImportPlan plan, NetBoxClient client) = await Plan(NoRegions("a", "b", "c"), ParentAndChildren());
        using (client)
        {
            var selection = new PlanSelection(plan);
            PlanEntry a = plan.Entries.Single(e => e.SourceId == 1), b = plan.Entries.Single(e => e.SourceId == 2);
            Assert.Equal(3, selection.Count);

            Assert.Equal([1L, 2L, 3L], selection.Set(a, false).Select(e => e.SourceId).Order());
            Assert.Equal(0, selection.Count);

            Assert.Equal([b, a], selection.Set(b, true));
            Assert.False(selection.IsSelected(plan.Entries.Single(e => e.SourceId == 3)));
            Assert.Empty(selection.Set(b, true));

            selection.SelectAll();
            Assert.Equal(3, selection.Count);
            selection.SelectNone();
            Assert.Equal(0, selection.CountOf(PlanAction.Create));
        }
    }

    [Fact]
    public async Task OnlySelectedObjectsAreWritten()
    {
        RecordedTransport transport = NoRegions("a", "b", "c").Answering(HttpMethod.Post, "api/dcim/regions/", CreateRegions());
        (ImportPlan plan, NetBoxClient client) = await Plan(transport, ParentAndChildren());
        using (client)
        {
            var selection = new PlanSelection(plan);
            selection.Set(plan.Entries.Single(e => e.SourceId == 3), false);

            ImportResult result = await new ImportApplier(client, SchemaFixture.Catalog).ApplyAsync(
                plan, cancellationToken: TestContext.Current.CancellationToken, selection: selection);

            Assert.Equal(2, transport.Writes.Count);
            Assert.DoesNotContain(transport.Writes, w => w.Contains("\"slug\":\"c\"", StringComparison.Ordinal));
            ApplyEntry c = result.Entries.Single(e => e.Plan.SourceId == 3);
            Assert.Equal(ApplyOutcome.Skipped, c.Outcome);
            Assert.True(c.NotSelected);
            Assert.Equal(2, result.Count(ApplyOutcome.Created));
            Assert.False(result.HasFailures);
        }
    }

    [Fact]
    public async Task ASelectionOfAnotherPlanIsRefused()
    {
        (ImportPlan plan, NetBoxClient client) = await Plan(NoRegions("a", "b", "c"), ParentAndChildren());
        (ImportPlan other, NetBoxClient otherClient) = await Plan(NoRegions("a", "b", "c"), ParentAndChildren());
        using (client)
        using (otherClient)
        {
            await Assert.ThrowsAsync<ArgumentException>(() => new ImportApplier(client, SchemaFixture.Catalog).ApplyAsync(
                plan, cancellationToken: TestContext.Current.CancellationToken, selection: new PlanSelection(other)));
        }
    }

    [Fact]
    public async Task IndependentObjectsOfOneTypeAreCreatedWithOneRequest()
    {
        RecordedTransport transport = NoRegions("a", "b", "c").Answering(HttpMethod.Post, "api/dcim/regions/", CreateRegions());

        ImportResult result = await Import(transport, Set(("dcim.region", RegionJson(1, "a")), ("dcim.region", RegionJson(2, "b")), ("dcim.region", RegionJson(3, "c"))));

        string write = Assert.Single(transport.Writes);
        Assert.StartsWith("""POST api/dcim/regions/ [{"name":"a",""", write, StringComparison.Ordinal);
        Assert.Equal([100L, 101L, 102L], result.Entries.Select(e => e.TargetId!.Value).Order());
        Assert.Equal((1, 1, 0), (result.Requests, result.BulkRequests, result.Fallbacks));
    }

    [Fact]
    public async Task ARejectedBulkRequestIsRepeatedObjectByObject()
    {
        RecordedTransport transport = NoRegions("a", "b", "c").Answering(HttpMethod.Post, "api/dcim/regions/", CreateRegions("b"));

        ImportResult result = await Import(transport, Set(("dcim.region", RegionJson(1, "a")), ("dcim.region", RegionJson(2, "b")), ("dcim.region", RegionJson(3, "c"))));

        Assert.Equal(4, transport.Writes.Count);
        Assert.Equal(ApplyOutcome.Failed, result.Entries.Single(e => e.Plan.Label == "b").Outcome);
        Assert.Equal(2, result.Count(ApplyOutcome.Created));
        Assert.Equal((4, 1, 1), (result.Requests, result.BulkRequests, result.Fallbacks));
    }

    [Fact]
    public async Task ObjectsThatDependOnEachOtherAreNotInTheSameRequest()
    {
        RecordedTransport transport = NoRegions("a", "b", "c").Answering(HttpMethod.Post, "api/dcim/regions/", CreateRegions());

        ImportResult result = await Import(transport, Set(("dcim.region", RegionJson(1, "a")), ("dcim.region", RegionJson(2, "b", "a")), ("dcim.region", RegionJson(3, "c", "a"))));

        Assert.Equal(2, transport.Writes.Count);
        Assert.Contains("\"parent\":100", transport.Writes[1], StringComparison.Ordinal);
        Assert.Equal(3, result.Count(ApplyOutcome.Created));
    }

    [Fact]
    public async Task BatchSizeOneWritesEveryObjectOnItsOwn()
    {
        RecordedTransport transport = NoRegions("a", "b").Answering(HttpMethod.Post, "api/dcim/regions/", CreateRegions());

        ImportResult result = await Import(transport, Set(("dcim.region", RegionJson(1, "a")), ("dcim.region", RegionJson(2, "b"))), batchSize: 1);

        Assert.Equal(2, transport.Writes.Count);
        Assert.Equal(0, result.BulkRequests);
    }

    [Fact]
    public async Task BulkUpdatesCarryTheIds()
    {
        RecordedTransport transport = new RecordedTransport()
            .With(Lookup("dcim.region", "slug", "a", "b"), 200, Results(
                """{"id": 7, "name": "a", "slug": "a", "parent": null, "description": "old"}""",
                """{"id": 8, "name": "b", "slug": "b", "parent": null, "description": "old"}"""))
            .With(HttpMethod.Patch, "api/dcim/regions/", 200, """[{"id": 7}, {"id": 8}]""");
        static string Changed(long id, string slug) => RegionJson(id, slug).Replace("\"parent\": null", "\"parent\": null, \"description\": \"new\"", StringComparison.Ordinal);

        ImportResult result = await Import(transport, Set(("dcim.region", Changed(1, "a")), ("dcim.region", Changed(2, "b"))));

        Assert.Equal(["""PATCH api/dcim/regions/ [{"description":"new","id":7},{"description":"new","id":8}]"""], transport.Writes);
        Assert.Equal(2, result.Count(ApplyOutcome.Updated));
    }

    private static ApplyEntry Entry(ImportResult result, string type) => result.Entries.Single(e => e.Plan.Type == type);

    private const string Region = """{"$id": 3, "name": "Europe", "slug": "europe", "parent": null}""";

    private const string Site = """
        {"$id": 4, "name": "HQ", "slug": "hq", "status": "active",
         "region": {"$ref": "dcim.region", "$id": 3, "$display": "Europe", "parent": null, "slug": "europe"}}
        """;

    private static RecordedTransport RegionAndSite() => new RecordedTransport()
        .With(Lookup("dcim.region", "slug", "europe"), 200, Results())
        .With(Lookup("dcim.site", "slug", "hq"), 200, Results(TargetSite));

    [Fact]
    public async Task CreatesAndUpdatesWithTheIdsOfTheTarget()
    {
        RecordedTransport transport = RegionAndSite().With(HttpMethod.Post, "api/dcim/regions/", 201, """{"id": 77}""")
            .With(HttpMethod.Patch, "api/dcim/sites/40/", 200, """{"id": 40}""");

        ImportResult result = await Import(transport, Set(("dcim.region", Region), ("dcim.site", Site)));

        Assert.Equal(
        [
            """POST api/dcim/regions/ {"name":"Europe","slug":"europe","parent":null}""",
            """PATCH api/dcim/sites/40/ {"status":"active","region":77}""",
        ], transport.Writes);
        Assert.Equal(ApplyOutcome.Created, Entry(result, "dcim.region").Outcome);
        Assert.Equal(77, Entry(result, "dcim.region").TargetId);
        Assert.Equal(ApplyOutcome.Updated, Entry(result, "dcim.site").Outcome);
        Assert.False(result.HasFailures);
    }

    [Fact]
    public async Task ARejectedObjectFailsTheObjectsThatDependOnIt()
    {
        RecordedTransport transport = RegionAndSite()
            .With(HttpMethod.Post, "api/dcim/regions/", 400, """{"slug": ["region with this slug already exists."]}""");

        ImportResult result = await Import(transport, Set(("dcim.region", Region), ("dcim.site", Site)));

        Assert.Single(transport.Writes);
        Assert.Contains("slug: region with this slug already exists.", Assert.Single(Entry(result, "dcim.region").Messages), StringComparison.Ordinal);
        ApplyEntry site = Entry(result, "dcim.site");
        Assert.Equal(ApplyOutcome.Failed, site.Outcome);
        Assert.Contains("Hängt von dcim.region „europe“ ab", site.Messages[0], StringComparison.Ordinal);
        Assert.True(result.HasFailures);
    }

    [Fact]
    public async Task BreaksTheCycleAndAdoptsComponentsOfNewDevices()
    {
        const string device = """{"$ref": "dcim.device", "$id": 1, "site": {"slug": "hq"}, "tenant": null, "name": "sw1"}""";
        RecordedTransport transport = new RecordedTransport()
            .With(Lookup("dcim.site", "slug", "hq"), 200, Results(TargetSite))
            .With(Lookup("dcim.device", "name", "sw1"), 200, Results())
            .With(Lookup("dcim.interface", "name", "eth0"), 200, Results())
            .With(Lookup("ipam.ipaddress", "address"), 200, Results())
            .With(HttpMethod.Post, "api/dcim/devices/", 201, """{"id": 500}""")
            .With("api/dcim/interfaces/?device_id=500&limit=1000&offset=0", 200, Results("""{"id": 900, "name": "eth0"}"""))
            .With(HttpMethod.Patch, "api/dcim/interfaces/900/", 200, """{"id": 900}""")
            .With(HttpMethod.Post, "api/ipam/ip-addresses/", 201, """{"id": 901}""")
            .With(HttpMethod.Patch, "api/dcim/devices/500/", 200, """{"id": 500}""");

        ImportResult result = await Import(transport, Set(
            ("dcim.device", """
                {"$id": 1, "name": "sw1", "site": {"$ref": "dcim.site", "$id": 4, "slug": "hq"}, "tenant": null, "status": "active",
                 "primary_ip4": {"$ref": "ipam.ipaddress", "$id": 7, "vrf": null, "address": "192.0.2.10/24"}}
                """),
            ("dcim.interface", $$"""{"$id": 2, "device": {{device}}, "name": "eth0", "type": "1000base-t"}"""),
            ("ipam.ipaddress", """
                {"$id": 7, "address": "192.0.2.10/24", "vrf": null, "status": "active",
                 "assigned_object": {"$ref": "dcim.interface", "$id": 2, "device": {"site": {"slug": "hq"}, "tenant": null, "name": "sw1"}, "name": "eth0"}}
                """)));

        Assert.Equal(
        [
            """POST api/dcim/devices/ {"name":"sw1","site":40,"tenant":null,"status":"active"}""",
            """PATCH api/dcim/interfaces/900/ {"device":500,"name":"eth0","type":"1000base-t"}""",
            """POST api/ipam/ip-addresses/ {"address":"192.0.2.10/24","vrf":null,"status":"active","assigned_object_type":"dcim.interface","assigned_object_id":900}""",
            """PATCH api/dcim/devices/500/ {"primary_ip4":901}""",
        ], transport.Writes);
        ApplyEntry iface = Entry(result, "dcim.interface");
        Assert.True(iface.Adopted);
        Assert.Equal(ApplyOutcome.Updated, iface.Outcome);
        Assert.Equal(900, iface.TargetId);
        Assert.False(result.HasFailures);
    }

    [Fact]
    public async Task APlanWithErrorsIsOnlyAppliedWhenErrorsAreSkipped()
    {
        RecordedTransport transport = new RecordedTransport()
            .With(Lookup("dcim.region", "slug", "europe", "asia", "world"), 200, Results())
            .With(HttpMethod.Post, "api/dcim/regions/", 201, """{"id": 78}""");
        const string broken = """{"$id": 5, "name": "Asia", "slug": "asia", "parent": {"$ref": "dcim.region", "$id": 99, "parent": null, "slug": "world"}}""";
        var set = Set(("dcim.region", Region), ("dcim.region", broken));

        await Assert.ThrowsAsync<InvalidOperationException>(() => Import(transport, set));
        Assert.Empty(transport.Writes);

        ImportResult result = await Import(transport, set, skipErrors: true);

        Assert.Equal(["""POST api/dcim/regions/ {"name":"Europe","slug":"europe","parent":null}"""], transport.Writes);
        Assert.Equal(ApplyOutcome.NotRun, result.Entries.Single(e => e.Plan.SourceId == 5).Outcome);
        Assert.False(result.HasFailures);
    }

    [Fact]
    public async Task ALostConnectionStopsTheImport()
    {
        RecordedTransport transport = RegionAndSite()
            .Throwing("api/dcim/regions/", new NetBoxConnectionException("Keine Verbindung."));

        ImportResult result = await Import(transport, Set(("dcim.region", Region), ("dcim.site", Site)));

        Assert.Equal("Keine Verbindung.", result.AbortReason);
        Assert.All(result.Entries, e => Assert.Equal(ApplyOutcome.NotRun, e.Outcome));
        Assert.Contains("unbekannt", Entry(result, "dcim.region").Messages[0], StringComparison.Ordinal);
        Assert.True(result.HasFailures);
    }

    [Fact]
    public async Task CancellingStopsBeforeTheNextRequest()
    {
        using var cancellation = new CancellationTokenSource();
        RecordedTransport transport = RegionAndSite();
        transport.With(HttpMethod.Post, "api/dcim/regions/", 201, """{"id": 77}""");
        using var client = new NetBoxClient(transport);
        ImportPlan plan = await new ImportPlanner(client, SchemaFixture.Catalog).PlanAsync(
            Set(("dcim.region", Region), ("dcim.site", Site)), ImportMode.Upsert, cancellationToken: TestContext.Current.CancellationToken);
        var progress = new SynchronousProgress(p =>
        {
            if (p.Done == 1)
            {
                cancellation.Cancel();
            }
        });

        ImportResult result = await new ImportApplier(client, SchemaFixture.Catalog).ApplyAsync(plan, progress: progress, cancellationToken: cancellation.Token);

        Assert.True(result.Cancelled);
        Assert.Equal(ApplyOutcome.Created, Entry(result, "dcim.region").Outcome);
        Assert.Equal(ApplyOutcome.NotRun, Entry(result, "dcim.site").Outcome);
        Assert.Single(transport.Writes);
    }

    private sealed class SynchronousProgress(Action<ApplyProgress> report) : IProgress<ApplyProgress>
    {
        public void Report(ApplyProgress value) => report(value);
    }
}
