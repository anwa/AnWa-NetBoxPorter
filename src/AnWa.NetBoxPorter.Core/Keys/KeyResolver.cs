using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using AnWa.NetBoxPorter.Core.Api;
using AnWa.NetBoxPorter.Core.Schema;

namespace AnWa.NetBoxPorter.Core.Keys;

/// <summary>
/// Computes the natural keys of referenced objects. Every reference the normalizer meets is recorded through
/// <see cref="KeyOf"/>; <see cref="ResolveAsync"/> then computes the keys from the objects of the export, from the nested
/// objects of the API responses when they contain all key fields, and otherwise reads the missing objects from NetBox
/// (by ID, in batches, only with the key fields). Keys can contain references, whose keys are resolved the same way.
/// </summary>
public sealed class KeyResolver(NetBoxClient client, SchemaCatalog catalog) : IReferenceKeys
{
    /// <summary>IDs per request when objects are read by ID.</summary>
    public const int BatchSize = 100;

    private const int MaxDepth = 12;
    private const int MaxRounds = 25;

    private readonly Dictionary<ObjectRef, JsonElement> _sources = [];
    private readonly Dictionary<ObjectRef, JsonObject?> _keys = [];
    private readonly HashSet<ObjectRef> _referenced = [];
    private readonly HashSet<ObjectRef> _unavailable = [];
    private readonly HashSet<string> _noFieldsParameter = new(StringComparer.Ordinal);

    /// <summary>All objects referenced so far, in the order they were met.</summary>
    public IReadOnlyCollection<ObjectRef> Referenced => _referenced;

    /// <summary>Referenced objects that could not be read from NetBox (deleted, not permitted, or of an unknown type).</summary>
    public IReadOnlyCollection<ObjectRef> Unavailable => _unavailable;

    /// <summary>Registers a complete object (of the export) as the source of its own key.</summary>
    public void AddSource(string type, JsonElement element)
    {
        if (element.TryGetProperty("id", out JsonElement id) && id.TryGetInt64(out long value))
        {
            _sources[new ObjectRef(type, value)] = element;
        }
    }

    public JsonObject? KeyOf(ObjectRef target, JsonElement? nested)
    {
        _referenced.Add(target);
        Offer(target, nested);
        return _keys.TryGetValue(target, out JsonObject? key) && key is not null ? (JsonObject)key.DeepClone() : null;
    }

    /// <summary>Computes the keys of all referenced objects, reading missing objects from NetBox.</summary>
    public async Task ResolveAsync(CancellationToken cancellationToken = default)
    {
        for (int round = 0; round < MaxRounds; round++)
        {
            var missing = new HashSet<ObjectRef>();
            foreach (ObjectRef target in _referenced.ToList())
            {
                Compute(target, 0, missing);
            }

            if (missing.Count == 0)
            {
                return;
            }

            foreach (IGrouping<string, ObjectRef> group in missing.GroupBy(m => m.Type))
            {
                await FetchAsync(group.Key, group.Select(m => m.Id).ToList(), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Takes a nested object as key source when it contains all key fields.</summary>
    private void Offer(ObjectRef target, JsonElement? nested)
    {
        if (nested is { ValueKind: JsonValueKind.Object } element && !_sources.ContainsKey(target)
            && catalog.Find(target.Type) is { } type && HasAllFields(type, NaturalKeyTable.For(type), element))
        {
            _sources[target] = element;
        }
    }

    private static bool HasAllFields(ObjectTypeInfo type, NaturalKey key, JsonElement element) =>
        key.Fields.All(name => type.Field(name)?.Kind == FieldKind.GenericReference
            ? element.TryGetProperty(name + "_type", out _) && element.TryGetProperty(name + "_id", out _)
            : element.TryGetProperty(name, out _));

    /// <summary>The outcome of computing a key.</summary>
    private enum State
    {
        Done,
        Pending,
    }

    private State Compute(ObjectRef target, int depth, HashSet<ObjectRef> missing)
    {
        if (_keys.ContainsKey(target))
        {
            return State.Done;
        }

        if (depth > MaxDepth || _unavailable.Contains(target) || catalog.Find(target.Type) is not { } type
            || NaturalKeyTable.For(type) is not { HasKey: true } key)
        {
            _keys[target] = null;
            return State.Done;
        }

        if (!_sources.TryGetValue(target, out JsonElement source))
        {
            missing.Add(target);
            return State.Pending;
        }

        var result = new JsonObject();
        bool pending = false;
        foreach (string name in key.Fields)
        {
            FieldInfo field = type.Field(name)!;
            switch (field.Kind)
            {
                case FieldKind.Reference:
                    result[name] = Nested(source.TryGetProperty(name, out JsonElement r) ? r : default, null, depth, missing, ref pending);
                    break;

                case FieldKind.GenericReference:
                    string? nestedType = source.TryGetProperty(name + "_type", out JsonElement t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
                    JsonElement nestedId = source.TryGetProperty(name + "_id", out JsonElement i) ? i : default;
                    JsonElement nestedObject = source.TryGetProperty(name, out JsonElement o) ? o : default;
                    result[name] = nestedType is null || !nestedId.TryGetInt64(out long genericId)
                        ? null
                        : Generic(new ObjectRef(nestedType, genericId), nestedObject, depth, missing, ref pending);
                    break;

                case FieldKind.GenericReferenceList:
                    var list = new JsonArray();
                    if (source.TryGetProperty(name, out JsonElement items) && items.ValueKind == JsonValueKind.Array)
                    {
                        foreach (JsonElement item in items.EnumerateArray())
                        {
                            if (item.TryGetProperty("object_type", out JsonElement it) && it.GetString() is { } itemType
                                && item.TryGetProperty("object_id", out JsonElement ii) && ii.TryGetInt64(out long itemId))
                            {
                                list.Add(Generic(new ObjectRef(itemType, itemId), item.TryGetProperty("object", out JsonElement io) ? io : default, depth, missing, ref pending));
                            }
                        }
                    }

                    result[name] = list;
                    break;

                case FieldKind.Choice:
                    result[name] = source.TryGetProperty(name, out JsonElement c)
                        ? Scalar(c.ValueKind == JsonValueKind.Object && c.TryGetProperty("value", out JsonElement cv) ? cv : c)
                        : null;
                    break;

                default:
                    result[name] = source.TryGetProperty(name, out JsonElement v) ? Scalar(v) : null;
                    break;
            }
        }

        if (pending)
        {
            return State.Pending;
        }

        _keys[target] = result;
        return State.Done;
    }

    /// <summary>A reference inside a key: the key of the target without <c>$ref</c>, or only its <c>$id</c> when it has none.</summary>
    private JsonNode? Nested(JsonElement element, string? typeName, int depth, HashSet<ObjectRef> missing, ref bool pending)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty("id", out JsonElement id) || !id.TryGetInt64(out long value))
        {
            return null;
        }

        string? type = typeName;
        if (type is null && element.TryGetProperty("url", out JsonElement url) && url.GetString() is { } text
            && catalog.TryParseObjectUrl(text, out ObjectTypeInfo? parsed, out _))
        {
            type = parsed!.Name;
        }

        if (type is null)
        {
            return new JsonObject { [Export.ObjectNormalizer.IdKey] = value };
        }

        var target = new ObjectRef(type, value);
        _referenced.Add(target);
        Offer(target, element);
        if (Compute(target, depth + 1, missing) == State.Pending)
        {
            pending = true;
            return null;
        }

        return _keys[target] is { } key ? key.DeepClone() : new JsonObject { [Export.ObjectNormalizer.IdKey] = value };
    }

    /// <summary>A generic reference inside a key keeps <c>$ref</c>, because the field does not tell the type.</summary>
    private JsonNode? Generic(ObjectRef target, JsonElement element, int depth, HashSet<ObjectRef> missing, ref bool pending)
    {
        _referenced.Add(target);
        if (element.ValueKind == JsonValueKind.Object)
        {
            Offer(target, element);
        }

        if (Compute(target, depth + 1, missing) == State.Pending)
        {
            pending = true;
            return null;
        }

        var reference = new JsonObject { [Export.ObjectNormalizer.RefKey] = target.Type };
        if (_keys[target] is { } key)
        {
            foreach ((string name, JsonNode? value) in key)
            {
                reference[name] = value?.DeepClone();
            }
        }
        else
        {
            reference[Export.ObjectNormalizer.IdKey] = target.Id;
        }

        return reference;
    }

    private static JsonNode? Scalar(JsonElement element) =>
        element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined ? null : JsonNode.Parse(element.GetRawText());

    /// <summary>Reads objects by ID with only the key fields; objects that do not come back are unavailable.</summary>
    private async Task FetchAsync(string typeName, List<long> ids, CancellationToken cancellationToken)
    {
        if (catalog.Find(typeName) is not { } type)
        {
            foreach (long id in ids)
            {
                _unavailable.Add(new ObjectRef(typeName, id));
            }

            return;
        }

        NaturalKey key = NaturalKeyTable.For(type);
        foreach (long[] batch in ids.Chunk(BatchSize))
        {
            IReadOnlyList<JsonElement> found;
            try
            {
                found = await ReadByIdAsync(type, key, batch, cancellationToken).ConfigureAwait(false);
            }
            catch (NetBoxApiException ex) when (ex.StatusCode is 403 or 404)
            {
                found = [];
            }

            HashSet<long> returned = [];
            foreach (JsonElement element in found)
            {
                if (element.TryGetProperty("id", out JsonElement id) && id.TryGetInt64(out long value))
                {
                    _sources[new ObjectRef(typeName, value)] = element;
                    returned.Add(value);
                }
            }

            foreach (long id in batch.Where(i => !returned.Contains(i)))
            {
                _unavailable.Add(new ObjectRef(typeName, id));
            }
        }
    }

    private async Task<IReadOnlyList<JsonElement>> ReadByIdAsync(ObjectTypeInfo type, NaturalKey key, long[] ids, CancellationToken cancellationToken)
    {
        if (!_noFieldsParameter.Contains(type.Name) && type.FilterParameters.ContainsKey("fields"))
        {
            try
            {
                return (await client.GetListPageAsync(ByIdQuery(type, ids, Fields(type, key)), cancellationToken).ConfigureAwait(false)).Results;
            }
            catch (NetBoxApiException ex) when (ex.StatusCode == 400)
            {
                // Some endpoints reject a field list; read the whole objects instead.
                _noFieldsParameter.Add(type.Name);
            }
        }

        return (await client.GetListPageAsync(ByIdQuery(type, ids, null), cancellationToken).ConfigureAwait(false)).Results;
    }

    private static string Fields(ObjectTypeInfo type, NaturalKey key)
    {
        var fields = new List<string> { "id", "url", "display" };
        foreach (string name in key.Fields)
        {
            if (type.Field(name)?.Kind == FieldKind.GenericReference)
            {
                fields.AddRange([name + "_type", name + "_id", name]);
            }
            else
            {
                fields.Add(name);
            }
        }

        return string.Join(",", fields);
    }

    /// <summary>The list query for objects by ID: <c>?id=1&amp;id=2…&amp;limit=n</c>, optionally with a field list.</summary>
    public static string ByIdQuery(ObjectTypeInfo type, IReadOnlyCollection<long> ids, string? fields, bool omitReadOnly = false)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(ids);
        var query = new StringBuilder(type.Path).Append(CultureInfo.InvariantCulture, $"?limit={ids.Count}&ordering=id");
        foreach (long id in ids)
        {
            query.Append(CultureInfo.InvariantCulture, $"&id={id}");
        }

        if (fields is not null)
        {
            query.Append("&fields=").Append(Uri.EscapeDataString(fields));
        }
        else if (omitReadOnly && type.SupportsOmit && type.OmittableFields.Count > 0)
        {
            query.Append("&omit=").Append(Uri.EscapeDataString(string.Join(",", type.OmittableFields)));
        }

        return query.ToString();
    }
}
