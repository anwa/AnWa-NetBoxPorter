using AnWa.NetBoxPorter.Core.Schema;
using AnWa.NetBoxPorter.Tests.Support;

namespace AnWa.NetBoxPorter.Tests;

public sealed class SchemaCatalogTests
{
    private static SchemaCatalog Catalog => SchemaFixture.Catalog;

    [Fact]
    public void ReadsWritableListEndpointsOnly()
    {
        string[] endpoints = Catalog.Types.Select(t => t.Endpoint).ToArray();

        Assert.Contains("dcim.sites", endpoints);
        Assert.Contains("ipam.ip-addresses", endpoints);
        Assert.Contains("extras.bookmarks", endpoints);
        Assert.DoesNotContain("core.jobs", endpoints);   // read-only
        Assert.DoesNotContain("users.tokens", endpoints); // secrets, never exported
        Assert.DoesNotContain(endpoints, e => e.StartsWith("status", StringComparison.Ordinal));
        Assert.Equal(endpoints.Order(StringComparer.Ordinal), endpoints);
        Assert.Equal("4.7.7-Docker-5.1.2 (4.7)", Catalog.NetBoxVersion);
    }

    [Theory]
    [InlineData("dcim.sites", "dcim.site", "api/dcim/sites/", "Site")]
    [InlineData("ipam.ip-addresses", "ipam.ipaddress", "api/ipam/ip-addresses/", "IPAddress")]
    [InlineData("dcim.device-types", "dcim.devicetype", "api/dcim/device-types/", "DeviceType")]
    public void NamesTypesAfterTheirModel(string endpoint, string name, string path, string schema)
    {
        ObjectTypeInfo type = Assert.IsType<ObjectTypeInfo>(Catalog.Find(endpoint));

        Assert.Equal(name, type.Name);
        Assert.Equal(path, type.Path);
        Assert.Equal(schema, type.SchemaName);
        Assert.Same(type, Catalog.Find(name));
    }

    [Theory]
    [InlineData("dcim.device", "device_type", FieldKind.Reference, "dcim.devicetype")]
    [InlineData("dcim.device", "site", FieldKind.Reference, "dcim.site")]
    [InlineData("dcim.device", "primary_ip4", FieldKind.Reference, "ipam.ipaddress")]
    [InlineData("dcim.device", "status", FieldKind.Choice, null)]
    [InlineData("dcim.device", "tags", FieldKind.Tags, "extras.tag")]
    [InlineData("dcim.device", "custom_fields", FieldKind.CustomFields, null)]
    [InlineData("dcim.device", "local_context_data", FieldKind.Value, null)]
    [InlineData("dcim.device", "name", FieldKind.Value, null)]
    [InlineData("ipam.ipaddress", "assigned_object", FieldKind.GenericReference, null)]
    [InlineData("ipam.ipaddress", "nat_inside", FieldKind.Reference, "ipam.ipaddress")]
    [InlineData("ipam.prefix", "scope", FieldKind.GenericReference, null)]
    [InlineData("dcim.cable", "a_terminations", FieldKind.GenericReferenceList, null)]
    [InlineData("dcim.cable", "b_terminations", FieldKind.GenericReferenceList, null)]
    [InlineData("dcim.cable", "length_unit", FieldKind.Choice, null)]
    [InlineData("dcim.region", "parent", FieldKind.Reference, "dcim.region")]
    public void ClassifiesFields(string type, string field, FieldKind kind, string? target)
    {
        FieldInfo info = Assert.IsType<FieldInfo>(Catalog.Find(type)!.Field(field));

        Assert.Equal(kind, info.Kind);
        Assert.Equal(target, info.TargetType);
    }

    [Fact]
    public void LeavesOutReadOnlyFieldsAndTheIdHalvesOfGenericReferences()
    {
        ObjectTypeInfo device = Catalog.Find("dcim.device")!;
        ObjectTypeInfo address = Catalog.Find("ipam.ipaddress")!;
        string[] deviceFields = device.Fields.Select(f => f.Name).ToArray();

        foreach (string readOnly in (string[])["id", "url", "display", "created", "last_updated", "config_context", "primary_ip", "interface_count", "parent_device"])
        {
            Assert.DoesNotContain(readOnly, deviceFields);
            Assert.True(readOnly == "id" || device.OmittableFields.Contains(readOnly), readOnly);
        }

        Assert.DoesNotContain(address.Fields, f => f.Name is "assigned_object_type" or "assigned_object_id");
        Assert.DoesNotContain("assigned_object", address.OmittableFields); // its display text goes into the reference
    }

    [Fact]
    public void MarksRequiredAndNullableFields()
    {
        ObjectTypeInfo device = Catalog.Find("dcim.device")!;

        Assert.True(device.Field("device_type")!.Required);
        Assert.False(device.Field("device_type")!.Nullable);
        Assert.False(device.Field("tenant")!.Required);
        Assert.True(device.Field("tenant")!.Nullable);
    }

    [Fact]
    public void FindsBareIdsInPortMappings()
    {
        FieldInfo rearPorts = Catalog.Find("dcim.frontport")!.Field("rear_ports")!;
        FieldInfo frontPorts = Catalog.Find("dcim.rearport")!.Field("front_ports")!;

        Assert.Equal("dcim.rearport", rearPorts.NestedReferences!["rear_port"]);
        Assert.Equal("dcim.frontport", frontPorts.NestedReferences!["front_port"]);
    }

    [Theory]
    [InlineData("dcim", new[] { "dcim.cable", "dcim.devicerole", "dcim.devicetype", "dcim.device", "dcim.frontport", "dcim.interface", "dcim.macaddress", "dcim.manufacturer", "dcim.rearport", "dcim.region", "dcim.site" })]
    [InlineData("dcim.sites", new[] { "dcim.site" })]
    [InlineData("dcim.site, ipam.vrfs", new[] { "dcim.site", "ipam.vrf" })]
    [InlineData("extras", new[] { "extras.tag" })]
    [InlineData("extras.bookmarks", new[] { "extras.bookmark" })]
    [InlineData("DCIM.Sites", new[] { "dcim.site" })]
    public void SelectsAppsEndpointsAndTypes(string selector, string[] expected)
    {
        Assert.Equal(expected, Catalog.Select([selector]).Select(t => t.Name));
    }

    [Fact]
    public void SelectionHasNoDuplicatesAndKeepsCatalogOrder()
    {
        IReadOnlyList<ObjectTypeInfo> types = Catalog.Select(["ipam.vrfs", "dcim.sites", "dcim.site", "ipam.vrf"]);

        Assert.Equal(["dcim.site", "ipam.vrf"], types.Select(t => t.Name));
    }

    [Theory]
    [InlineData("dcim.nothing", "weder ein Bereich noch ein Endpunkt")]
    [InlineData("plugins.foo", "Plugin")]
    [InlineData("users.tokens", "Geheimnisse")]
    [InlineData("users.token", "Geheimnisse")]
    public void RefusesUnknownPluginAndSecretSelectors(string selector, string message)
    {
        var ex = Assert.Throws<SchemaException>(() => Catalog.Select([selector]));

        Assert.Contains(message, ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("https://netbox.test/api/dcim/sites/5/", "dcim.site", 5)]
    [InlineData("https://host.example/netbox/api/ipam/ip-addresses/1234/", "ipam.ipaddress", 1234)]
    [InlineData("http://10.0.0.1:8000/api/dcim/device-types/7/?brief=1", "dcim.devicetype", 7)]
    public void ParsesObjectUrls(string url, string type, long id)
    {
        Assert.True(Catalog.TryParseObjectUrl(url, out ObjectTypeInfo? parsed, out long parsedId));
        Assert.Equal(type, parsed!.Name);
        Assert.Equal(id, parsedId);
    }

    [Theory]
    [InlineData("https://netbox.test/api/dcim/sites/")]
    [InlineData("https://netbox.test/api/core/jobs/3/")]
    [InlineData("https://netbox.test/api/plugins/foo/bar/3/")]
    [InlineData("https://netbox.test/dcim/sites/5/")]
    [InlineData("https://netbox.test/api/dcim/sites/abc/")]
    public void IgnoresOtherUrls(string url)
    {
        Assert.False(Catalog.TryParseObjectUrl(url, out _, out _));
    }

    [Theory]
    [InlineData("dcim.devices", "site", "hq", true)]
    [InlineData("dcim.devices", "site_id", "12", true)]
    [InlineData("dcim.devices", "site_id", "hq", false)]
    [InlineData("dcim.devices", "unknown", "x", false)]
    [InlineData("dcim.devices", "q", "switch", true)]
    public void ChecksFilterValuesAgainstTheParameterType(string endpoint, string name, string value, bool accepted)
    {
        Assert.Equal(accepted, Catalog.Find(endpoint)!.AcceptsFilter(name, value));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("""{"paths":{},"components":{"schemas":{}}}""")]
    public void RefusesDocumentsThatAreNoNetBoxSchema(string json)
    {
        Assert.Throws<SchemaException>(() => SchemaCatalog.Parse(json));
    }
}
