using System.Text.Json.Nodes;

using AnWa.NetBoxPorter.Core.Api;
using AnWa.NetBoxPorter.Core.Export;
using AnWa.NetBoxPorter.Core.Schema;
using AnWa.NetBoxPorter.Tests.Support;

namespace AnWa.NetBoxPorter.Tests;

public sealed class ExporterTests
{
    private static SchemaCatalog Catalog => SchemaFixture.Catalog;

    private static string SitesQuery(int limit, int offset, string extra = "") =>
        Exporter.BuildQuery(Catalog.Find("dcim.sites")!, new ExportRequest(["dcim.sites"], [], limit), offset) + extra;

    private static string Page(int count, params int[] ids)
    {
        IEnumerable<string> items = ids.Select(id =>
            $$$"""{"id": {{{id}}}, "name": "Site {{{id}}}", "slug": "site-{{{id}}}", "status": {"value": "active", "label": "Active"}}""");
        return $$"""{"count": {{count}}, "next": null, "previous": null, "results": [{{string.Join(",", items)}}]}""";
    }

    [Fact]
    public void QueryOrdersByIdOmitsReadOnlyFieldsAndAddsMatchingFilters()
    {
        ObjectTypeInfo devices = Catalog.Find("dcim.devices")!;
        var request = new ExportRequest(["dcim.devices"],
            [ExportFilter.Parse("site=hq"), ExportFilter.Parse("dcim.devices:status=active"), ExportFilter.Parse("dcim.sites:status=planned"), ExportFilter.Parse("q=a b&c")], 250);

        string query = Exporter.BuildQuery(devices, request, 500);

        Assert.StartsWith("api/dcim/devices/?limit=250&offset=500&ordering=id&omit=", query, StringComparison.Ordinal);
        Assert.Contains("config_context", query, StringComparison.Ordinal);
        Assert.EndsWith("&site=hq&status=active&q=a%20b%26c", query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadsAllPagesAndSortsById()
    {
        var transport = new RecordedTransport()
            .With(SitesQuery(2, 0), 200, Page(5, 4, 1))
            .With(SitesQuery(2, 2), 200, Page(5, 2, 5))
            .With(SitesQuery(2, 4), 200, Page(5, 3));
        using var client = new NetBoxClient(transport);
        var progress = new List<ExportProgress>();

        ExportDocument document = await new Exporter(client, Catalog).ExportAsync(
            new ExportRequest(["dcim.sites"], [], 2), "lab", "0.2.0", new SyncProgress<ExportProgress>(progress.Add), TestContext.Current.CancellationToken);

        List<JsonObject> sites = document.Objects["dcim.site"];
        Assert.Equal([1L, 2L, 3L, 4L, 5L], sites.Select(s => s["$id"]!.GetValue<long>()));
        Assert.Equal("active", sites[0]["status"]!.GetValue<string>());
        Assert.Equal(3, transport.Requests.Count);
        List<ExportProgress> reading = progress.Where(p => p.Phase == ExportPhase.Reading).ToList();
        Assert.Equal([2, 4, 5], reading.Select(p => p.Read));
        Assert.All(reading, p => Assert.Equal(5, p.Total));
        Assert.Equal("lab", document.Header.SourceProfile);
        Assert.Equal("4.7.7-Docker-5.1.2 (4.7)", document.Header.SourceNetBoxVersion);
        Assert.Equal(["dcim.sites"], document.Header.Selection);
    }

    [Fact]
    public async Task StopsWhenAPageIsEmpty()
    {
        var transport = new RecordedTransport()
            .With(SitesQuery(2, 0), 200, Page(9, 1, 2))
            .With(SitesQuery(2, 2), 200, Page(9));
        using var client = new NetBoxClient(transport);

        ExportDocument document = await new Exporter(client, Catalog).ExportAsync(
            new ExportRequest(["dcim.sites"], [], 2), "lab", "0.2.0", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(2, document.ObjectCount);
    }

    [Fact]
    public async Task ApiErrorsAreReportedWithNetBoxValidationMessages()
    {
        var transport = new RecordedTransport().With(SitesQuery(2, 0), 400, """{"site": ["Enter a whole number."]}""");
        using var client = new NetBoxClient(transport);

        var ex = await Assert.ThrowsAsync<NetBoxApiException>(() => new Exporter(client, Catalog).ExportAsync(
            new ExportRequest(["dcim.sites"], [], 2), "lab", "0.2.0", cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("site: Enter a whole number.", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FilterCheckWarnsAboutEndpointsThatIgnoreAFilter()
    {
        IReadOnlyList<ObjectTypeInfo> types = Catalog.Select(["dcim.devices", "ipam.vrfs"]);

        IReadOnlyList<string> warnings = Exporter.CheckFilters(types, [ExportFilter.Parse("site=hq")], Catalog);

        Assert.Contains("ipam.vrfs", Assert.Single(warnings), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("nothing=1", "kein ausgewählter Endpunkt")]
    [InlineData("dcim.sites:status=active", "nicht ausgewählt")]
    [InlineData("dcim.devices:nothing=1", "kennt den Filter")]
    [InlineData("dcim.devices:site_id=hq", "Typ integer")]
    public void FilterCheckRefusesFiltersThatApplyNowhere(string filter, string message)
    {
        IReadOnlyList<ObjectTypeInfo> types = Catalog.Select(["dcim.devices"]);

        var ex = Assert.Throws<SchemaException>(() => Exporter.CheckFilters(types, [ExportFilter.Parse(filter)], Catalog));

        Assert.Contains(message, ex.Message, StringComparison.Ordinal);
    }

    private const string Api = "https://netbox.test/api/";

    private static string ListQuery(string endpoint) =>
        Exporter.BuildQuery(Catalog.Find(endpoint)!, new ExportRequest([endpoint], []), 0);

    private static string Dependencies(string type, params long[] ids) =>
        Core.Keys.KeyResolver.ByIdQuery(Catalog.Find(type)!, ids, null, omitReadOnly: true);

    private static string Results(params string[] items) => $"{{\"count\": {items.Length}, \"results\": [{string.Join(",", items)}]}}";

    private static RecordedTransport BookmarkSource() => new RecordedTransport()
        .With(ListQuery("extras.bookmarks"), 200, Results(
            $$$"""{"id": 1, "object_type": "dcim.site", "object_id": 2, "object": {"id": 2, "url": "{{{Api}}}dcim/sites/2/", "display": "HQ", "name": "HQ"}, "user": {"id": 7, "url": "{{{Api}}}users/users/7/", "display": "admin", "username": "admin"}}"""))
        .With(Dependencies("dcim.site", 2), 200, Results(
            $$$"""{"id": 2, "name": "HQ", "slug": "hq", "status": {"value": "active", "label": "Active"}, "region": {"id": 3, "url": "{{{Api}}}dcim/regions/3/", "display": "Europe", "slug": "europe"}, "tags": []}"""))
        .With(Dependencies("dcim.region", 3), 200, Results("""{"id": 3, "name": "Europe", "slug": "europe", "parent": null}"""));

    [Fact]
    public async Task WithDependenciesAddsReferencedObjectsTransitively()
    {
        RecordedTransport transport = BookmarkSource();
        using var client = new NetBoxClient(transport);

        ExportDocument document = await new Exporter(client, Catalog).ExportAsync(
            new ExportRequest(["extras.bookmarks"], [], WithDependencies: true), "lab", "0.3.0", cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(document.Header.WithDependencies);
        Assert.Equal(["dcim.region", "dcim.site", "extras.bookmark"], document.Objects.Keys);
        Assert.Equal(1, document.Dependencies["dcim.site"]);
        Assert.Equal(1, document.Dependencies["dcim.region"]);
        Assert.False(document.Dependencies.ContainsKey("extras.bookmark"));

        JsonObject bookmark = document.Objects["extras.bookmark"][0];
        Assert.Equal("""{"$ref":"dcim.site","$id":2,"$display":"HQ","slug":"hq"}""", bookmark["object"]!.ToJsonString());
        Assert.Equal("""{"$ref":"users.user","$id":7,"$display":"admin","username":"admin"}""", bookmark["user"]!.ToJsonString());
        Assert.Equal("""{"$ref":"dcim.region","$id":3,"$display":"Europe","parent":null,"slug":"europe"}""",
            document.Objects["dcim.site"][0]["region"]!.ToJsonString());
    }

    [Fact]
    public async Task WithDependenciesDoesNotFollowUsers()
    {
        RecordedTransport transport = BookmarkSource();
        using var client = new NetBoxClient(transport);

        ExportDocument document = await new Exporter(client, Catalog).ExportAsync(
            new ExportRequest(["extras.bookmarks"], [], WithDependencies: true), "lab", "0.3.0", cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(document.Objects.ContainsKey("users.user"));
        Assert.DoesNotContain(transport.Requests, r => r.Contains("api/users/users/", StringComparison.Ordinal) && !r.Contains("fields=", StringComparison.Ordinal));
        Assert.Contains("1 × users.user", Assert.Single(document.Warnings), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutDependenciesOnlyReadsKeys()
    {
        RecordedTransport transport = BookmarkSource()
            .With(Core.Keys.KeyResolver.ByIdQuery(Catalog.Find("dcim.site")!, [2], "id,url,display,slug"), 200,
                Results("""{"id": 2, "url": "https://netbox.test/api/dcim/sites/2/", "display": "HQ", "slug": "hq"}"""));
        using var client = new NetBoxClient(transport);

        ExportDocument document = await new Exporter(client, Catalog).ExportAsync(
            new ExportRequest(["extras.bookmarks"], []), "lab", "0.3.0", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(["extras.bookmark"], document.Objects.Keys);
        Assert.Empty(document.Dependencies);
        Assert.Equal("hq", document.Objects["extras.bookmark"][0]["object"]!["slug"]!.GetValue<string>());
        Assert.DoesNotContain(transport.Requests, r => r.Contains("omit=", StringComparison.Ordinal) && r.Contains("id=2", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WarnsAboutReferencesThatCannotBeRead()
    {
        RecordedTransport transport = new RecordedTransport()
            .With(ListQuery("extras.bookmarks"), 200, Results(
                $$$"""{"id": 1, "object_type": "dcim.site", "object_id": 9, "object": null, "user": null}"""))
            .With(Core.Keys.KeyResolver.ByIdQuery(Catalog.Find("dcim.site")!, [9], "id,url,display,slug"), 200, Results());
        using var client = new NetBoxClient(transport);

        ExportDocument document = await new Exporter(client, Catalog).ExportAsync(
            new ExportRequest(["extras.bookmarks"], []), "lab", "0.3.0", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Contains("dcim.site#9", Assert.Single(document.Warnings), StringComparison.Ordinal);
        Assert.Equal("""{"$ref":"dcim.site","$id":9}""", document.Objects["extras.bookmark"][0]["object"]!.ToJsonString());
    }

    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
