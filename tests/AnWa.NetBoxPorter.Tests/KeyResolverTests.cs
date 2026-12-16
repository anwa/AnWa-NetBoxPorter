using System.Text.Json;
using System.Text.Json.Nodes;

using AnWa.NetBoxPorter.Core.Api;
using AnWa.NetBoxPorter.Core.Keys;
using AnWa.NetBoxPorter.Core.Schema;
using AnWa.NetBoxPorter.Tests.Support;

namespace AnWa.NetBoxPorter.Tests;

public sealed class KeyResolverTests
{
    private const string Base = "https://netbox.test/api/";
    private static SchemaCatalog Catalog => SchemaFixture.Catalog;

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static string ById(string type, string fields, params long[] ids) =>
        KeyResolver.ByIdQuery(Catalog.Find(type)!, ids, fields);

    private static string Device(long id, string name, long siteId, string siteSlug) =>
        $$$"""{"id": {{{id}}}, "url": "{{{Base}}}dcim/devices/{{{id}}}/", "display": "{{{name}}}", "name": "{{{name}}}", "site": {"id": {{{siteId}}}, "url": "{{{Base}}}dcim/sites/{{{siteId}}}/", "display": "S", "slug": "{{{siteSlug}}}"}, "tenant": null}""";

    private static JsonElement BriefDevice(long id) =>
        Json($$$"""{"id": {{{id}}}, "url": "{{{Base}}}dcim/devices/{{{id}}}/", "display": "sw{{{id}}}", "name": "sw{{{id}}}", "description": ""}""");

    [Fact]
    public async Task UsesObjectsOfTheExportWithoutRequests()
    {
        var transport = new RecordedTransport();
        using var client = new NetBoxClient(transport);
        var resolver = new KeyResolver(client, Catalog);
        resolver.AddSource("dcim.device", Json(Device(46, "sw1", 2, "hq")));

        resolver.KeyOf(new ObjectRef("dcim.device", 46), BriefDevice(46));
        await resolver.ResolveAsync(TestContext.Current.CancellationToken);
        JsonObject key = resolver.KeyOf(new ObjectRef("dcim.device", 46), null)!;

        Assert.Empty(transport.Requests);
        Assert.Equal("""{"site":{"slug":"hq"},"tenant":null,"name":"sw1"}""", key.ToJsonString());
    }

    [Fact]
    public async Task TakesKeysFromNestedObjectsThatContainAllKeyFields()
    {
        var transport = new RecordedTransport();
        using var client = new NetBoxClient(transport);
        var resolver = new KeyResolver(client, Catalog);

        resolver.KeyOf(new ObjectRef("dcim.site", 2), Json($$"""{"id": 2, "url": "{{Base}}dcim/sites/2/", "display": "HQ", "name": "HQ", "slug": "hq"}"""));
        await resolver.ResolveAsync(TestContext.Current.CancellationToken);

        Assert.Empty(transport.Requests);
        Assert.Equal("""{"slug":"hq"}""", resolver.KeyOf(new ObjectRef("dcim.site", 2), null)!.ToJsonString());
    }

    [Fact]
    public async Task ReadsMissingObjectsByIdWithOnlyTheKeyFields()
    {
        var transport = new RecordedTransport()
            .With(ById("dcim.device", "id,url,display,site,tenant,name", 46, 47), 200,
                $$"""{"count": 2, "results": [{{Device(46, "sw1", 2, "hq")}}, {{Device(47, "sw2", 3, "branch")}}]}""");
        using var client = new NetBoxClient(transport);
        var resolver = new KeyResolver(client, Catalog);

        resolver.KeyOf(new ObjectRef("dcim.device", 46), BriefDevice(46));
        resolver.KeyOf(new ObjectRef("dcim.device", 47), BriefDevice(47));
        await resolver.ResolveAsync(TestContext.Current.CancellationToken);

        Assert.Single(transport.Requests);
        Assert.Equal("""{"site":{"slug":"branch"},"tenant":null,"name":"sw2"}""", resolver.KeyOf(new ObjectRef("dcim.device", 47), null)!.ToJsonString());
        Assert.Empty(resolver.Unavailable);
    }

    [Fact]
    public async Task ResolvesKeysThatContainReferencesOverSeveralLevels()
    {
        // MAC address -> interface (generic) -> device -> site.
        var transport = new RecordedTransport()
            .With(ById("dcim.interface", "id,url,display,device,name", 10), 200,
                $$$"""{"count": 1, "results": [{"id": 10, "url": "{{{Base}}}dcim/interfaces/10/", "display": "eth0", "name": "eth0", "device": {{{BriefDevice(46).GetRawText()}}}}]}""")
            .With(ById("dcim.device", "id,url,display,site,tenant,name", 46), 200, $$"""{"count": 1, "results": [{{Device(46, "sw1", 2, "hq")}}]}""");
        using var client = new NetBoxClient(transport);
        var resolver = new KeyResolver(client, Catalog);
        resolver.AddSource("dcim.macaddress", Json($$$"""
            {"id": 5, "mac_address": "AA:BB:CC:DD:EE:FF", "assigned_object_type": "dcim.interface", "assigned_object_id": 10,
             "assigned_object": {"id": 10, "url": "{{{Base}}}dcim/interfaces/10/", "display": "eth0", "name": "eth0", "device": {"id": 46, "url": "{{{Base}}}dcim/devices/46/", "display": "sw1", "name": "sw1"} } }
            """));

        resolver.KeyOf(new ObjectRef("dcim.macaddress", 5), null);
        await resolver.ResolveAsync(TestContext.Current.CancellationToken);

        Assert.Equal(
            """{"mac_address":"AA:BB:CC:DD:EE:FF","assigned_object":{"$ref":"dcim.interface","device":{"site":{"slug":"hq"},"tenant":null,"name":"sw1"},"name":"eth0"}}""",
            resolver.KeyOf(new ObjectRef("dcim.macaddress", 5), null)!.ToJsonString());
    }

    [Fact]
    public async Task FallsBackToWholeObjectsWhenTheFieldListIsRejected()
    {
        var transport = new RecordedTransport()
            .With(ById("dcim.device", "id,url,display,site,tenant,name", 46), 400, """{"fields": ["Unknown field."]}""")
            .With(ById("dcim.device", null!, 46), 200, $$"""{"count": 1, "results": [{{Device(46, "sw1", 2, "hq")}}]}""");
        using var client = new NetBoxClient(transport);
        var resolver = new KeyResolver(client, Catalog);

        resolver.KeyOf(new ObjectRef("dcim.device", 46), BriefDevice(46));
        await resolver.ResolveAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(resolver.KeyOf(new ObjectRef("dcim.device", 46), null));
        Assert.Equal(2, transport.Requests.Count);
    }

    [Fact]
    public async Task ReportsObjectsThatCannotBeRead()
    {
        var transport = new RecordedTransport()
            .With(ById("dcim.device", "id,url,display,site,tenant,name", 46), 200, """{"count": 0, "results": []}""");
        using var client = new NetBoxClient(transport);
        var resolver = new KeyResolver(client, Catalog);

        resolver.KeyOf(new ObjectRef("dcim.device", 46), BriefDevice(46));
        resolver.KeyOf(new ObjectRef("plugins.thing", 1), null);
        await resolver.ResolveAsync(TestContext.Current.CancellationToken);

        Assert.Null(resolver.KeyOf(new ObjectRef("dcim.device", 46), null));
        Assert.Contains(new ObjectRef("dcim.device", 46), resolver.Unavailable);
    }

    [Fact]
    public async Task ReferencesToTargetsWithoutKeyCarryTheSourceId()
    {
        // A key field referencing a type the catalog does not know (owner is not in the fixture).
        var transport = new RecordedTransport();
        using var client = new NetBoxClient(transport);
        var resolver = new KeyResolver(client, Catalog);
        resolver.AddSource("dcim.device", Json("""{"id": 46, "name": "sw1", "tenant": null, "site": {"id": 2, "display": "HQ"}}"""));

        resolver.KeyOf(new ObjectRef("dcim.device", 46), null);
        await resolver.ResolveAsync(TestContext.Current.CancellationToken);

        Assert.Equal("""{"site":{"$id":2},"tenant":null,"name":"sw1"}""", resolver.KeyOf(new ObjectRef("dcim.device", 46), null)!.ToJsonString());
    }

    [Fact]
    public void QueryReadsObjectsById()
    {
        string query = KeyResolver.ByIdQuery(Catalog.Find("dcim.sites")!, [3, 1], "id,slug");

        Assert.Equal("api/dcim/sites/?limit=2&ordering=id&id=3&id=1&fields=id%2Cslug", query);
    }
}
