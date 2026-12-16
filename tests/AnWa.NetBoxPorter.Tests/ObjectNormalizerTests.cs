using System.Text.Json;
using System.Text.Json.Nodes;

using AnWa.NetBoxPorter.Core.Export;
using AnWa.NetBoxPorter.Core.Keys;
using AnWa.NetBoxPorter.Tests.Support;

namespace AnWa.NetBoxPorter.Tests;

public sealed class ObjectNormalizerTests
{
    private static readonly FakeKeys Keys = new();
    private static readonly ObjectNormalizer Normalizer = new(SchemaFixture.Catalog, Keys);

    /// <summary>Knows the key of every site (its slug from the nested object) and records all references.</summary>
    private sealed class FakeKeys : IReferenceKeys
    {
        public List<ObjectRef> Seen { get; } = [];

        public JsonObject? KeyOf(ObjectRef target, JsonElement? nested)
        {
            lock (Seen)
            {
                Seen.Add(target);
            }

            return target.Type == "dcim.site" && nested is { } n && n.TryGetProperty("slug", out JsonElement slug)
                ? new JsonObject { ["slug"] = slug.GetString() }
                : null;
        }
    }

    private static JsonObject Normalize(string type, string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return Normalizer.Normalize(document.RootElement, SchemaFixture.Catalog.Find(type)!);
    }

    [Fact]
    public void WritesWritableFieldsWithReferencesChoicesAndTags()
    {
        JsonObject device = Normalize("dcim.device", """
            {
              "id": 46, "url": "https://netbox.test/api/dcim/devices/46/", "display": "sw1", "name": "sw1",
              "device_type": {"id": 17, "url": "https://netbox.test/api/dcim/device-types/17/", "display": "SG3428",
                              "manufacturer": {"id": 3, "url": "https://netbox.test/api/dcim/manufacturers/3/", "display": "TP-Link", "slug": "tp-link"},
                              "model": "SG3428", "slug": "sg3428"},
              "site": {"id": 2, "url": "https://netbox.test/api/dcim/sites/2/", "display": "Forchheim", "name": "Forchheim", "slug": "forchheim"},
              "tenant": null,
              "status": {"value": "planned", "label": "Planned"},
              "face": {"value": "front", "label": "Front"},
              "position": 1.0,
              "primary_ip4": {"id": 90, "url": "https://netbox.test/api/ipam/ip-addresses/90/", "display": "10.0.0.1/24", "family": {"value": 4, "label": "IPv4"}, "address": "10.0.0.1/24"},
              "tags": [{"id": 1, "url": "https://netbox.test/api/extras/tags/1/", "display": "Core", "name": "Core", "slug": "core", "color": "ff0000"}],
              "custom_fields": {"software_version": null, "owner_site": {"id": 2, "url": "https://netbox.test/api/dcim/sites/2/", "display": "Forchheim", "slug": "forchheim"}},
              "local_context_data": {"ntp": ["10.0.0.5"]},
              "config_context": {"secret": "never exported"},
              "created": "2026-01-01T00:00:00Z",
              "interface_count": 28
            }
            """);

        Assert.Equal(46, device["$id"]!.GetValue<long>());
        Assert.Equal("sw1", device["name"]!.GetValue<string>());
        Assert.Equal("planned", device["status"]!.GetValue<string>());
        Assert.Equal("front", device["face"]!.GetValue<string>());
        Assert.Null(device["tenant"]);
        Assert.True(device.ContainsKey("tenant"));
        Assert.Equal(["core"], device["tags"]!.AsArray().Select(t => t!.GetValue<string>()));
        lock (Keys.Seen)
        {
            Assert.Contains(new ObjectRef("extras.tag", 1), Keys.Seen);
            Assert.Contains(new ObjectRef("dcim.devicetype", 17), Keys.Seen);
        }

        Assert.Equal("""{"ntp":["10.0.0.5"]}""", device["local_context_data"]!.ToJsonString());

        JsonObject site = device["site"]!.AsObject();
        Assert.Equal("dcim.site", site["$ref"]!.GetValue<string>());
        Assert.Equal(2, site["$id"]!.GetValue<long>());
        Assert.Equal("Forchheim", site["$display"]!.GetValue<string>());
        Assert.Equal("forchheim", site["slug"]!.GetValue<string>());
        Assert.False(site.ContainsKey("name"));

        JsonObject address = device["primary_ip4"]!.AsObject();
        Assert.Equal("ipam.ipaddress", address["$ref"]!.GetValue<string>());
        Assert.False(address.ContainsKey("slug"));

        JsonObject customSite = device["custom_fields"]!["owner_site"]!.AsObject();
        Assert.Equal("dcim.site", customSite["$ref"]!.GetValue<string>());
        Assert.Null(device["custom_fields"]!["software_version"]);

        foreach (string left in (string[])["id", "url", "display", "config_context", "created", "interface_count"])
        {
            Assert.False(device.ContainsKey(left), left);
        }
    }

    [Fact]
    public void JoinsGenericReferences()
    {
        JsonObject address = Normalize("ipam.ipaddress", """
            {
              "id": 7, "address": "10.0.0.1/24",
              "assigned_object_type": "dcim.interface", "assigned_object_id": 1553,
              "assigned_object": {"id": 1553, "url": "https://netbox.test/api/dcim/interfaces/1553/", "display": "vlan 300", "name": "vlan 300",
                                  "device": {"id": 46, "url": "https://netbox.test/api/dcim/devices/46/", "display": "sw1", "name": "sw1"}}
            }
            """);
        JsonObject unassigned = Normalize("ipam.ipaddress", """{"id": 8, "address": "10.0.0.2/24", "assigned_object_type": null, "assigned_object_id": null, "assigned_object": null}""");

        JsonObject reference = address["assigned_object"]!.AsObject();
        Assert.Equal("dcim.interface", reference["$ref"]!.GetValue<string>());
        Assert.Equal(1553, reference["$id"]!.GetValue<long>());
        Assert.Equal("vlan 300", reference["$display"]!.GetValue<string>());
        Assert.False(address.ContainsKey("assigned_object_type"));
        Assert.False(address.ContainsKey("assigned_object_id"));
        Assert.True(unassigned.ContainsKey("assigned_object"));
        Assert.Null(unassigned["assigned_object"]);
    }

    [Fact]
    public void WritesCableTerminationsAsReferences()
    {
        JsonObject cable = Normalize("dcim.cable", """
            {
              "id": 3, "status": {"value": "connected", "label": "Connected"}, "type": "cat6", "length_unit": null,
              "a_terminations": [{"object_type": "dcim.interface", "object_id": 10, "object": {"id": 10, "url": "https://netbox.test/api/dcim/interfaces/10/", "display": "eth0"}}],
              "b_terminations": [{"object_type": "dcim.frontport", "object_id": 4}]
            }
            """);

        JsonObject a = cable["a_terminations"]![0]!.AsObject();
        JsonObject b = cable["b_terminations"]![0]!.AsObject();
        Assert.Equal(("dcim.interface", 10L, "eth0"), (a["$ref"]!.GetValue<string>(), a["$id"]!.GetValue<long>(), a["$display"]!.GetValue<string>()));
        Assert.Equal(("dcim.frontport", 4L), (b["$ref"]!.GetValue<string>(), b["$id"]!.GetValue<long>()));
        Assert.Equal("connected", cable["status"]!.GetValue<string>());
        Assert.Null(cable["length_unit"]);
    }

    [Fact]
    public void ReplacesBareIdsInPortMappings()
    {
        JsonObject port = Normalize("dcim.frontport", """
            {"id": 1, "name": "1", "rear_ports": [{"position": 1, "rear_port": 22, "rear_port_position": 3}]}
            """);

        JsonObject mapping = port["rear_ports"]![0]!.AsObject();
        Assert.Equal(1, mapping["position"]!.GetValue<int>());
        Assert.Equal(3, mapping["rear_port_position"]!.GetValue<int>());
        Assert.Equal("dcim.rearport", mapping["rear_port"]!["$ref"]!.GetValue<string>());
        Assert.Equal(22, mapping["rear_port"]!["$id"]!.GetValue<long>());
    }

    [Fact]
    public void KeepsFieldsMissingFromTheResponseAbsent()
    {
        JsonObject site = Normalize("dcim.site", """{"id": 1, "name": "HQ", "slug": "hq"}""");

        Assert.Equal(["$id", "name", "slug"], site.Select(p => p.Key));
    }
}
