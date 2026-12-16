using System.Text.Json.Nodes;

using AnWa.NetBoxPorter.Core.Export;
using AnWa.NetBoxPorter.Core.Import;
using AnWa.NetBoxPorter.Tests.Support;

namespace AnWa.NetBoxPorter.Tests;

public sealed class ImportSourceTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    private static ExportDocument Document(string type, params string[] objects)
    {
        var document = new ExportDocument(new ExportHeader("0.4.0", "lab", "4.7.7", DateTimeOffset.Now, [type], []));
        document.ObjectsOf(type).AddRange(objects.Select(o => JsonNode.Parse(o)!.AsObject()));
        return document;
    }

    [Fact]
    public void MergesFilesAndFolders()
    {
        string folder = _temp.File("export");
        ExportFileWriter.Write(Document("dcim.site", """{"$id": 2, "slug": "b"}""", """{"$id": 1, "slug": "a"}"""), folder, ExportFormat.Yaml);
        string file = _temp.File("tags.json");
        ExportFileWriter.Write(Document("extras.tag", """{"$id": 1, "slug": "core"}"""), file, ExportFormat.Json);

        ImportSet set = ImportSource.Load([folder, file]);

        Assert.Equal(2, set.Files.Count);
        Assert.Equal(3, set.ObjectCount);
        Assert.Equal([1L, 2L], set.Objects["dcim.site"].Select(o => o["$id"]!.GetValue<long>()));
    }

    [Fact]
    public void OnlyKeepsTheFilesAndTheObjectsOfTheGivenTypes()
    {
        string sites = _temp.File("sites.yaml"), tags = _temp.File("tags.yaml");
        ExportFileWriter.Write(Document("dcim.site", """{"$id": 1, "slug": "a"}"""), sites, ExportFormat.Yaml);
        ExportFileWriter.Write(Document("extras.tag", """{"$id": 1, "slug": "core"}"""), tags, ExportFormat.Yaml);
        ImportSet set = ImportSource.Load([sites, tags]);

        ImportSet only = set.Only(["extras.tag", "dcim.device"]);

        Assert.Equal(set.Files, only.Files);
        Assert.Equal(["extras.tag"], only.Objects.Keys);
        Assert.Equal(2, set.ObjectCount);
    }

    [Fact]
    public void TheSameObjectInTwoFilesIsReadOnce()
    {
        string a = _temp.File("a.yaml"), b = _temp.File("b.json");
        ExportFileWriter.Write(Document("dcim.site", """{"$id": 1, "slug": "a", "weight": 1.0}"""), a, ExportFormat.Yaml);
        ExportFileWriter.Write(Document("dcim.site", """{"$id": 1, "slug": "a", "weight": 1}"""), b, ExportFormat.Json);

        Assert.Single(ImportSource.Load([a, b]).Objects["dcim.site"]);
    }

    [Fact]
    public void DifferentObjectsWithTheSameIdAreRefused()
    {
        string a = _temp.File("a.yaml"), b = _temp.File("b.yaml");
        ExportFileWriter.Write(Document("dcim.site", """{"$id": 1, "slug": "a"}"""), a, ExportFormat.Yaml);
        ExportFileWriter.Write(Document("dcim.site", """{"$id": 1, "slug": "x"}"""), b, ExportFormat.Yaml);

        var error = Assert.Throws<ExportFileException>(() => ImportSource.Load([a, b]));
        Assert.Contains("verschiedenem Inhalt", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MissingPathsAndEmptyFoldersAreRefused()
    {
        Assert.Throws<ExportFileException>(() => ImportSource.Load([_temp.File("missing.yaml")]));
        Directory.CreateDirectory(_temp.File("empty"));
        Assert.Throws<ExportFileException>(() => ImportSource.Load([_temp.File("empty")]));
    }

    [Fact]
    public void ObjectsWithoutIdAreRefused()
    {
        string a = _temp.File("a.yaml");
        ExportFileWriter.Write(Document("dcim.site", """{"slug": "a"}"""), a, ExportFormat.Yaml);

        Assert.Throws<ExportFileException>(() => ImportSource.Load([a]));
    }
}
