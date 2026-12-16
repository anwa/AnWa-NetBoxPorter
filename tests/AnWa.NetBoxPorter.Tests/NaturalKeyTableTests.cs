using AnWa.NetBoxPorter.Core.Keys;
using AnWa.NetBoxPorter.Core.Schema;
using AnWa.NetBoxPorter.Tests.Support;

namespace AnWa.NetBoxPorter.Tests;

public sealed class NaturalKeyTableTests
{
    private static NaturalKey KeyOf(string type) => NaturalKeyTable.For(SchemaFixture.Catalog.Find(type)!);

    private static ObjectTypeInfo Type(string name, params FieldInfo[] fields) =>
        new(name, name.Split('.')[0], name + "s", $"api/{name.Replace('.', '/')}s/", "X", fields, new Dictionary<string, string>(), true, []);

    private static FieldInfo Value(string name) => new(name, FieldKind.Value, null, false, false);

    private static FieldInfo Reference(string name, string target) => new(name, FieldKind.Reference, target, true, false);

    [Theory]
    [InlineData("dcim.site", "slug")]
    [InlineData("dcim.region", "parent,slug")]
    [InlineData("dcim.devicetype", "manufacturer,slug")]
    [InlineData("dcim.device", "site,tenant,name")]
    [InlineData("dcim.interface", "device,name")]
    [InlineData("dcim.frontport", "device,name")]
    [InlineData("dcim.cable", "a_terminations,b_terminations")]
    [InlineData("dcim.macaddress", "mac_address,assigned_object")]
    [InlineData("ipam.ipaddress", "vrf,address")]
    [InlineData("ipam.prefix", "vrf,prefix")]
    [InlineData("ipam.vrf", "name,rd")]
    [InlineData("extras.tag", "slug")]
    [InlineData("extras.bookmark", "object,user")]
    [InlineData("tenancy.tenant", "slug")]
    [InlineData("users.user", "username")]
    public void KnowsTheKeysOfNetBoxTypes(string type, string fields)
    {
        NaturalKey key = KeyOf(type);

        Assert.Equal(NaturalKeySource.Table, key.Source);
        Assert.Equal(fields.Split(','), key.Fields);
    }

    [Fact]
    public void EveryKeyFieldOfTheFixtureTypesExists()
    {
        foreach (ObjectTypeInfo type in SchemaFixture.Catalog.Types)
        {
            NaturalKey key = NaturalKeyTable.For(type);

            Assert.True(key.Source == NaturalKeySource.Table, $"{type.Name} is not in the table");
            Assert.All(key.Fields, field => Assert.NotNull(type.Field(field)));
        }
    }

    [Fact]
    public void TableEntriesAreWellFormed()
    {
        foreach (string type in NaturalKeyTable.KnownTypes)
        {
            Assert.Matches("^[a-z0-9]+\\.[a-z0-9]+$", type);
        }

        Assert.Contains("extras.journalentry", NaturalKeyTable.KnownTypes);
    }

    [Fact]
    public void JournalEntriesHaveNoKey()
    {
        NaturalKey key = NaturalKeyTable.For(Type("extras.journalentry", Value("comments"), Value("kind")));

        Assert.Equal(NaturalKeySource.None, key.Source);
        Assert.False(key.HasKey);
    }

    [Fact]
    public void FallsBackToTheDefaultWhenTheSchemaLacksATableField()
    {
        // A NetBox version without the manufacturer field on device types.
        NaturalKey key = NaturalKeyTable.For(Type("dcim.devicetype", Value("model"), Value("slug")));

        Assert.Equal(NaturalKeySource.Default, key.Source);
        Assert.Equal(["slug"], key.Fields);
    }

    [Fact]
    public void DefaultRulePrefersSlug()
    {
        NaturalKey key = NaturalKeyTable.For(Type("future.widget", Value("name"), Value("slug"), Reference("device", "dcim.device")));

        Assert.Equal(["slug"], key.Fields);
        Assert.Equal(NaturalKeySource.Default, key.Source);
    }

    [Fact]
    public void DefaultRuleCombinesNameWithTheParent()
    {
        NaturalKey key = NaturalKeyTable.For(Type("future.port", Value("name"), Reference("site", "dcim.site"), Reference("device", "dcim.device")));

        Assert.Equal(["device", "name"], key.Fields);
    }

    [Fact]
    public void DefaultRuleUsesTheNameAlone()
    {
        Assert.Equal(["name"], NaturalKeyTable.For(Type("future.thing", Value("name"), Value("description"))).Fields);
    }

    [Fact]
    public void DefaultRuleWithoutNameHasNoKey()
    {
        NaturalKey key = NaturalKeyTable.For(Type("future.link", Value("description")));

        Assert.Equal(NaturalKeySource.None, key.Source);
        Assert.Empty(key.Fields);
    }
}
