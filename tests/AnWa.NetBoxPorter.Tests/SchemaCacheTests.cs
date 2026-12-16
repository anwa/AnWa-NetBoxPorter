using AnWa.NetBoxPorter.Core.Api;
using AnWa.NetBoxPorter.Core.Schema;
using AnWa.NetBoxPorter.Tests.Support;

namespace AnWa.NetBoxPorter.Tests;

public sealed class SchemaCacheTests : IDisposable
{
    private const string SchemaPath = "api/schema/?format=json";
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    private static RecordedTransport Server(string status = "status-4.7.json") =>
        new RecordedTransport().WithFixture("api/status/", status).WithFixture(SchemaPath, SchemaFixture.File);

    [Fact]
    public async Task DownloadsOnceAndThenReadsFromTheCache()
    {
        var cache = new SchemaCache(_temp.File("cache"));
        RecordedTransport transport = Server();
        using var client = new NetBoxClient(transport);

        SchemaLoadResult first = await cache.LoadAsync(client, refresh: false, TestContext.Current.CancellationToken);
        SchemaLoadResult second = await cache.LoadAsync(client, refresh: false, TestContext.Current.CancellationToken);
        SchemaLoadResult refreshed = await cache.LoadAsync(client, refresh: true, TestContext.Current.CancellationToken);

        Assert.False(first.FromCache);
        Assert.True(second.FromCache);
        Assert.False(refreshed.FromCache);
        Assert.Equal(2, transport.Requests.Count(r => r.EndsWith(SchemaPath, StringComparison.Ordinal)));
        Assert.True(File.Exists(first.CacheFile));
        Assert.Equal(first.Catalog.Types.Count, second.Catalog.Types.Count);
        Assert.Empty(Directory.GetFiles(_temp.File("cache"), "*.tmp"));
    }

    [Fact]
    public async Task ReplacesADamagedCacheFile()
    {
        var cache = new SchemaCache(_temp.File("cache"));
        using var client = new NetBoxClient(Server());
        SchemaLoadResult first = await cache.LoadAsync(client, refresh: false, TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(first.CacheFile, "{ broken", TestContext.Current.CancellationToken);

        SchemaLoadResult second = await cache.LoadAsync(client, refresh: false, TestContext.Current.CancellationToken);

        Assert.False(second.FromCache);
    }

    [Fact]
    public async Task RefusesUnsupportedVersionsBeforeLoadingTheSchema()
    {
        var cache = new SchemaCache(_temp.File("cache"));
        RecordedTransport transport = Server("status-4.4-plugins.json");
        using var client = new NetBoxClient(transport);

        await Assert.ThrowsAsync<NetBoxUnsupportedException>(() => cache.LoadAsync(client, refresh: false, TestContext.Current.CancellationToken));
        Assert.DoesNotContain(transport.Requests, r => r.EndsWith(SchemaPath, StringComparison.Ordinal));
    }

    [Fact]
    public void KeyDependsOnVersionAndPlugins()
    {
        var plain = new NetBoxStatus("4.7.7", "4.7.7-Docker/5.1", null, null, new Dictionary<string, string?>());
        var withPlugin = plain with { Plugins = new Dictionary<string, string?> { ["netbox_bgp"] = "0.15" } };

        string key = SchemaCache.KeyFor(plain);

        Assert.StartsWith("netbox-4.7.7-Docker_5.1-", key, StringComparison.Ordinal);
        Assert.NotEqual(key, SchemaCache.KeyFor(withPlugin));
        Assert.Equal(key, SchemaCache.KeyFor(plain with { }));
    }
}
