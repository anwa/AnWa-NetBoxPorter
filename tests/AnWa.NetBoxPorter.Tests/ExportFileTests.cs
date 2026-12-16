using System.Text.Json.Nodes;

using AnWa.NetBoxPorter.Core.Export;
using AnWa.NetBoxPorter.Tests.Support;

namespace AnWa.NetBoxPorter.Tests;

public sealed class ExportFileTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    private static ExportDocument Sample()
    {
        var document = new ExportDocument(new ExportHeader("0.2.0", "lab", "4.7.7", new DateTimeOffset(2026, 12, 16, 9, 30, 0, TimeSpan.FromHours(1)),
            ["dcim.sites", "dcim.regions"], ["status=active"]));
        document.ObjectsOf("dcim.site").Add(new JsonObject
        {
            ["$id"] = 12,
            ["name"] = "Hauptsitz Köln",
            ["slug"] = "hq",
            ["status"] = "active",
            ["latitude"] = 50.94,
            ["region"] = new JsonObject { ["$ref"] = "dcim.region", ["$id"] = 3, ["$display"] = "Europe: West", ["slug"] = "europe" },
            ["tenant"] = null,
            ["tags"] = new JsonArray("core", "yes", "on"),
            ["custom_fields"] = new JsonObject { ["cost_center"] = "4711", ["since"] = "2026-01-01", ["flag"] = true, ["empty"] = "" },
            ["comments"] = "Zeile 1\nZeile 2 # kein Kommentar",
        });
        document.ObjectsOf("dcim.region");
        return document;
    }

    [Theory]
    [InlineData("export.json")]
    [InlineData("export.yaml")]
    [InlineData("export.yml")]
    public void SingleFileRoundTrips(string name)
    {
        ExportDocument document = Sample();
        string file = _temp.File(name);

        IReadOnlyList<string> files = ExportFileWriter.Write(document, file, ExportFileWriter.FormatOfPath(file)!.Value);
        ExportDocument read = ExportFileWriter.Read(file);

        Assert.Equal(file, Assert.Single(files));
        Assert.Equal(document.Header with { Selection = [], Filters = [] }, read.Header with { Selection = [], Filters = [] });
        Assert.Equal(document.Header.Selection, read.Header.Selection);
        Assert.Equal(document.Header.Filters, read.Header.Filters);
        Assert.Equal(["dcim.region", "dcim.site"], read.Objects.Keys);
        Assert.Empty(read.Objects["dcim.region"]);
        Assert.True(JsonNode.DeepEquals(document.Objects["dcim.site"][0], read.Objects["dcim.site"][0]),
            read.Objects["dcim.site"][0].ToJsonString());
    }

    [Fact]
    public void YamlQuotesStringsOtherReadersWouldTakeForOtherTypes()
    {
        string yaml = ExportFileWriter.Serialize(Sample().Header, Sample().Objects, ExportFormat.Yaml);

        Assert.Contains("cost_center: \"4711\"", yaml, StringComparison.Ordinal);
        Assert.Contains("since: \"2026-01-01\"", yaml, StringComparison.Ordinal);
        Assert.Contains("- \"yes\"", yaml, StringComparison.Ordinal);
        Assert.Contains("- \"on\"", yaml, StringComparison.Ordinal);
        Assert.Contains("flag: true", yaml, StringComparison.Ordinal);
        Assert.Contains("tenant: null", yaml, StringComparison.Ordinal);
        Assert.Contains("slug: hq", yaml, StringComparison.Ordinal);
        Assert.Contains("format: anwa-netboxporter", yaml, StringComparison.Ordinal);
        Assert.DoesNotContain("...", yaml, StringComparison.Ordinal);
    }

    [Fact]
    public void FolderGetsOneDocumentPerTypeWithObjects()
    {
        string folder = _temp.File("out");

        IReadOnlyList<string> files = ExportFileWriter.Write(Sample(), folder, ExportFormat.Yaml);

        string file = Assert.Single(files);
        Assert.Equal(Path.Combine(folder, "dcim.site.yaml"), file);
        ExportDocument read = ExportFileWriter.Read(file);
        Assert.Equal("lab", read.Header.SourceProfile);
        Assert.Equal(["dcim.site"], read.Objects.Keys);
    }

    [Fact]
    public void FilesHaveNoByteOrderMarkAndNoSecrets()
    {
        string file = _temp.File("export.json");
        ExportFileWriter.Write(Sample(), file, ExportFormat.Json);

        byte[] bytes = File.ReadAllBytes(file);
        string text = File.ReadAllText(file);
        Assert.NotEqual(0xEF, bytes[0]);
        Assert.DoesNotContain("token", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("http", text, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("{\"format\": \"other\", \"formatVersion\": 1}", "keine Exportdatei")]
    [InlineData("format: anwa-netboxporter\nformatVersion: 2\n", "Formatversion 2")]
    [InlineData("format: anwa-netboxporter\nformatVersion: 1\nobjects:\n  dcim.site: 5\n", "keine Liste")]
    [InlineData("{ not json", "kein gültiges JSON oder YAML")]
    [InlineData("key: [unclosed", "kein gültiges JSON oder YAML")]
    public void RefusesInvalidDocuments(string text, string message)
    {
        var ex = Assert.Throws<ExportFileException>(() => ExportFileWriter.Parse(text, "test"));

        Assert.Contains(message, ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("plain", true)]
    [InlineData("10.0.0.1/24", true)]
    [InlineData("", false)]
    [InlineData("true", false)]
    [InlineData("No", false)]
    [InlineData("null", false)]
    [InlineData("~", false)]
    [InlineData("12", false)]
    [InlineData("1.5", false)]
    [InlineData("1e3", false)]
    [InlineData("0x1F", false)]
    [InlineData("12:30", false)]
    [InlineData("2026-12-16", false)]
    [InlineData("#RT73", false)]
    [InlineData("- item", false)]
    [InlineData("a: b", false)]
    [InlineData(" lead", false)]
    [InlineData("Köln", true)]
    [InlineData("{module}-LC", false)]
    public void KnowsWhichStringsNeedQuotes(string value, bool plain)
    {
        Assert.Equal(plain, YamlConverter.IsPlainSafe(value));
    }
}
