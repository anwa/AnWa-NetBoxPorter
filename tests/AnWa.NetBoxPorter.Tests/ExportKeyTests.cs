using System.Text.Json.Nodes;

using AnWa.NetBoxPorter.Core.Keys;
using AnWa.NetBoxPorter.Tests.Support;

namespace AnWa.NetBoxPorter.Tests;

public sealed class ExportKeyTests
{
    private static JsonObject Json(string text) => JsonNode.Parse(text)!.AsObject();

    [Fact]
    public void KeyOfAnObjectHasTheShapeOfResolvedKeys()
    {
        JsonObject device = Json("""
            {"$id": 46, "name": "sw1", "tenant": null,
             "site": {"$ref": "dcim.site", "$id": 2, "$display": "HQ", "slug": "hq"}, "status": "active"}
            """);

        JsonObject key = ExportKey.Of(SchemaFixture.Catalog.Find("dcim.device")!, device)!;

        Assert.Equal("""{"site":{"slug":"hq"},"tenant":null,"name":"sw1"}""", key.ToJsonString());
    }

    [Fact]
    public void GenericKeyPartsKeepTheirType()
    {
        JsonObject mac = Json("""
            {"$id": 5, "mac_address": "AA:BB:CC:DD:EE:FF",
             "assigned_object": {"$ref": "dcim.interface", "$id": 10, "$display": "eth0", "device": {"site": {"slug": "hq"}, "tenant": null, "name": "sw1"}, "name": "eth0"}}
            """);

        JsonObject key = ExportKey.Of(SchemaFixture.Catalog.Find("dcim.macaddress")!, mac)!;

        Assert.Equal(
            """{"mac_address":"AA:BB:CC:DD:EE:FF","assigned_object":{"$ref":"dcim.interface","device":{"site":{"slug":"hq"},"tenant":null,"name":"sw1"},"name":"eth0"}}""",
            key.ToJsonString());
    }

    [Fact]
    public void KeyPartsWithoutKeyKeepTheSourceId()
    {
        JsonObject device = Json("""{"$id": 46, "name": "sw1", "tenant": null, "site": {"$ref": "dcim.site", "$id": 2}}""");

        Assert.Equal("""{"site":{"$id":2},"tenant":null,"name":"sw1"}""", ExportKey.Of(SchemaFixture.Catalog.Find("dcim.device")!, device)!.ToJsonString());
    }

    [Fact]
    public void ReferenceKeyIsEverythingButRefIdAndDisplay()
    {
        Assert.Equal("""{"slug":"hq"}""", ExportKey.OfReference(Json("""{"$ref": "dcim.site", "$id": 2, "$display": "HQ", "slug": "hq"}"""))!.ToJsonString());
        Assert.Null(ExportKey.OfReference(Json("""{"$ref": "dcim.site", "$id": 2}""")));
    }

    [Fact]
    public void TextNamesEachPartOnce()
    {
        JsonObject key = Json("""{"site": {"slug": "hq"}, "location": {"site": {"slug": "hq"}, "parent": null, "slug": "og"}, "name": "R1"}""");

        Assert.Equal("hq / og / R1", ExportKey.Text(key));
        Assert.Equal("#7", ExportKey.Text(Json("""{"$id": 7}""")));
    }

    [Theory]
    [InlineData("1", "1.0")]
    [InlineData("1.50", "1.5")]
    [InlineData("""{"b": 1, "a": 2}""", """{"a": 2, "b": 1}""")]
    public void CanonicalTextIgnoresNumberFormAndMemberOrder(string a, string b)
    {
        Assert.True(JsonCanon.Equal(JsonNode.Parse(a), JsonNode.Parse(b)));
    }

    [Theory]
    [InlineData("1", "\"1\"")]
    [InlineData("[1, 2]", "[2, 1]")]
    [InlineData("null", "\"\"")]
    public void CanonicalTextKeepsTypesAndListOrder(string a, string b)
    {
        Assert.False(JsonCanon.Equal(JsonNode.Parse(a), JsonNode.Parse(b)));
    }
}
