using AnWa.NetBoxPorter.Core.Schema;

namespace AnWa.NetBoxPorter.Tests.Support;

/// <summary>
/// The catalog of <c>Fixtures/schema-4.7-subset.json</c>: a part of the real NetBox 4.7.7 schema with the endpoints
/// sites, regions, devices, device types, manufacturers, device roles, interfaces, cables, front and rear ports,
/// IP addresses, prefixes, VRFs, MAC addresses, tags, bookmarks, users, tokens, tenants, jobs and status (query
/// parameters shortened).
/// </summary>
internal static class SchemaFixture
{
    public const string File = "schema-4.7-subset.json";

    private static readonly Lazy<SchemaCatalog> Lazy = new(() => SchemaCatalog.Parse(Fixtures.Read(File)));

    public static SchemaCatalog Catalog => Lazy.Value;
}
