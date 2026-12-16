using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

using AnWa.NetBoxPorter.Core.Api;
using AnWa.NetBoxPorter.Core.Export;
using AnWa.NetBoxPorter.Core.Keys;
using AnWa.NetBoxPorter.Core.Schema;

namespace AnWa.NetBoxPorter.Core.Import;

/// <summary>An object of the target, normalized like an exported object (references with the keys of the target).</summary>
public sealed record TargetObject(long Id, JsonObject Normalized);

/// <summary>
/// Finds objects of the target instance by natural key. Lookups are collected first and then read type by type:
/// candidates are read with a filter on a plain key field (for example <c>name=sw1&amp;name=sw2</c>), or all objects of
/// the type when no key field can be filtered. The keys of the candidates are computed with a <see cref="KeyResolver"/>
/// on the target and compared exactly, so the filter only has to narrow the candidates down.
/// </summary>
public sealed class TargetIndex(NetBoxClient client, SchemaCatalog catalog, int pageSize = ExportRequest.DefaultPageSize, int batchSize = 50)
{
    private readonly SortedDictionary<string, Dictionary<string, JsonObject>> _lookups = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, List<TargetObject>>> _found = new(StringComparer.Ordinal);

    /// <summary>Requests a lookup of <paramref name="key"/> in <paramref name="type"/>.</summary>
    public void Add(string type, JsonObject key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (!_lookups.TryGetValue(type, out Dictionary<string, JsonObject>? keys))
        {
            keys = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
            _lookups[type] = keys;
        }

        keys.TryAdd(JsonCanon.Of(key), key);
    }

    /// <summary>The target objects with this key: none, one, or several when the key is not unique in the target.</summary>
    public IReadOnlyList<TargetObject> Find(string type, JsonObject key) =>
        _found.TryGetValue(type, out var byKey) && byKey.TryGetValue(JsonCanon.Of(key), out List<TargetObject>? objects) ? objects : [];

    /// <summary>Reads the candidates of all lookups and computes their keys.</summary>
    public async Task ResolveAsync(IProgress<ImportProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        var raw = new Dictionary<string, Dictionary<long, JsonElement>>(StringComparer.Ordinal);
        int index = 0;
        foreach ((string typeName, Dictionary<string, JsonObject> keys) in _lookups)
        {
            index++;
            if (catalog.Find(typeName) is not { } type || NaturalKeyTable.For(type) is not { HasKey: true } naturalKey)
            {
                continue;
            }

            var objects = new Dictionary<long, JsonElement>();
            raw[typeName] = objects;
            string? filterField = FilterField(type, naturalKey, keys.Values);
            if (filterField is null)
            {
                await ReadAsync(type, [], objects, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                List<string> values = keys.Values.Select(k => FilterValue(k[filterField])!).Distinct(StringComparer.Ordinal).ToList();
                foreach (string[] batch in values.Chunk(batchSize))
                {
                    List<ExportFilter> filters = batch.Select(v => new ExportFilter(type.Endpoint, filterField, v)).ToList();
                    await ReadAsync(type, filters, objects, cancellationToken).ConfigureAwait(false);
                }
            }

            progress?.Report(new ImportProgress(ImportPhase.Lookup, typeName, index, _lookups.Count));
        }

        // The keys of the candidates, and the keys of their references for the field comparison.
        progress?.Report(new ImportProgress(ImportPhase.Keys, string.Empty, 0, raw.Values.Sum(o => o.Count)));
        var keyResolver = new KeyResolver(client, catalog);
        var collector = new ObjectNormalizer(catalog, keyResolver);
        foreach ((string typeName, Dictionary<long, JsonElement> objects) in raw)
        {
            ObjectTypeInfo type = catalog.Find(typeName)!;
            foreach (JsonElement item in objects.Values)
            {
                keyResolver.AddSource(typeName, item);
                collector.Normalize(item, type);
                if (item.TryGetProperty("id", out JsonElement id) && id.TryGetInt64(out long value))
                {
                    // Only referenced objects get a key; every candidate needs one.
                    keyResolver.KeyOf(new ObjectRef(typeName, value), null);
                }
            }
        }

        await keyResolver.ResolveAsync(cancellationToken).ConfigureAwait(false);
        var normalizer = new ObjectNormalizer(catalog, keyResolver);
        foreach ((string typeName, Dictionary<long, JsonElement> objects) in raw)
        {
            ObjectTypeInfo type = catalog.Find(typeName)!;
            var byKey = new Dictionary<string, List<TargetObject>>(StringComparer.Ordinal);
            _found[typeName] = byKey;
            foreach ((long id, JsonElement item) in objects.OrderBy(o => o.Key))
            {
                if (keyResolver.KeyOf(new ObjectRef(typeName, id), null) is not { } key)
                {
                    continue;
                }

                string canonical = JsonCanon.Of(key);
                if (!byKey.TryGetValue(canonical, out List<TargetObject>? list))
                {
                    list = [];
                    byKey[canonical] = list;
                }

                list.Add(new TargetObject(id, normalizer.Normalize(item, type)));
            }
        }
    }

    /// <summary>A plain key field that every lookup has a value for and that the endpoint can filter by.</summary>
    private static string? FilterField(ObjectTypeInfo type, NaturalKey key, IEnumerable<JsonObject> lookups)
    {
        foreach (string name in key.Fields)
        {
            if (type.Field(name)?.Kind is not (FieldKind.Value or FieldKind.Choice) || !type.FilterParameters.ContainsKey(name))
            {
                continue;
            }

            if (lookups.All(k => FilterValue(k[name]) is { } value && type.AcceptsFilter(name, value)))
            {
                return name;
            }
        }

        return null;
    }

    private static string? FilterValue(JsonNode? node) => node is JsonValue value
        ? value.GetValueKind() switch
        {
            JsonValueKind.String => value.GetValue<string>(),
            JsonValueKind.Number => value.ToJsonString(),
            _ => null,
        }
        : null;

    private async Task ReadAsync(ObjectTypeInfo type, List<ExportFilter> filters, Dictionary<long, JsonElement> objects, CancellationToken cancellationToken)
    {
        var request = new ExportRequest([type.Endpoint], filters, pageSize);
        int offset = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ListPage page = await client.GetListPageAsync(Exporter.BuildQuery(type, request, offset), cancellationToken).ConfigureAwait(false);
            foreach (JsonElement item in page.Results)
            {
                if (item.TryGetProperty("id", out JsonElement id) && id.TryGetInt64(out long value))
                {
                    objects[value] = item;
                }
            }

            offset += page.Results.Count;
            if (page.Results.Count == 0 || offset >= page.Count)
            {
                return;
            }
        }
    }

    internal static string Describe(long id) => "#" + id.ToString(CultureInfo.InvariantCulture);
}
