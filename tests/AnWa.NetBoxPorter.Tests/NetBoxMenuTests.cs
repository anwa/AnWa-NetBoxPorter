using AnWa.NetBoxPorter.Core.Schema;
using AnWa.NetBoxPorter.Tests.Support;

namespace AnWa.NetBoxPorter.Tests;

public sealed class NetBoxMenuTests
{
    [Fact]
    public void EveryTypeIsListedOnce()
    {
        Assert.Equal(NetBoxMenu.All.Count, NetBoxMenu.All.Select(e => e.Type).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(NetBoxMenu.All, e => Assert.Contains('.', e.Type));
    }

    [Fact]
    public void KnownTypesGetTheirMenuAndOthersTheirApp()
    {
        Assert.Equal(new MenuEntry("Geräte", "Gerätekomponenten", "Schnittstellen", "dcim.interface"), NetBoxMenu.EntryOf("dcim.interface"));
        Assert.Equal(new MenuEntry(NetBoxMenu.OtherMenu, "extras", "bookmark", "extras.bookmark"), NetBoxMenu.EntryOf("extras.bookmark"));
    }

    [Fact]
    public void ArrangeFollowsTheMenuAndPutsOthersLast()
    {
        List<MenuEntry> arranged = NetBoxMenu.Arrange(["extras.bookmark", "ipam.ipaddress", "dcim.interface", "dcim.site", "dcim.device", "dcim.site"]);

        Assert.Equal(["dcim.site", "dcim.device", "dcim.interface", "ipam.ipaddress", "extras.bookmark"], arranged.Select(e => e.Type));
    }

    [Fact]
    public void AlmostEveryTypeOfTheSchemaIsInTheMenu()
    {
        string[] outside = SchemaFixture.Catalog.Types
            .Where(t => NetBoxMenu.EntryOf(t.Name).Menu == NetBoxMenu.OtherMenu)
            .Select(t => t.Name)
            .ToArray();

        Assert.True(outside.Length <= SchemaFixture.Catalog.Types.Count / 5, string.Join(", ", outside));
    }

    [Fact]
    public void SelectorsNameAWholeAppOrSingleEndpoints()
    {
        SchemaCatalog catalog = SchemaFixture.Catalog;
        List<ObjectTypeInfo> tenancy = catalog.Types.Where(t => t.App == "tenancy" && t.InAppSelection).ToList();

        Assert.Equal(["tenancy"], catalog.Selectors(tenancy));
        Assert.Equal(["dcim.devices", "dcim.sites"],
            catalog.Selectors([catalog.Find("dcim.site")!, catalog.Find("dcim.device")!]).Order(StringComparer.Ordinal));
        Assert.Empty(catalog.Selectors([]));
    }
}
