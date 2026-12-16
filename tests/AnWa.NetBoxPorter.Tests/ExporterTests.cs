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
        Assert.Equal([2, 4, 5], progress.Select(p => p.Read));
        Assert.All(progress, p => Assert.Equal(5, p.Total));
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

    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
