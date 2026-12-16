using System.Globalization;
using System.Text.Json.Nodes;

using AnWa.NetBoxPorter.Core.Export;
using AnWa.NetBoxPorter.Core.Schema;

namespace AnWa.NetBoxPorter.Core.Keys;

/// <summary>
/// Natural keys of objects and references as they are written in an export file. The result has the same shape as the
/// keys <see cref="KeyResolver"/> computes from NetBox objects, so that keys of both sides can be compared.
/// </summary>
public static class ExportKey
{
    /// <summary>The key of an exported object, or null when its type has no natural key.</summary>
    public static JsonObject? Of(ObjectTypeInfo type, JsonObject item)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(item);
        NaturalKey key = NaturalKeyTable.For(type);
        if (!key.HasKey)
        {
            return null;
        }

        var result = new JsonObject();
        foreach (string name in key.Fields)
        {
            JsonNode? value = item[name];
            result[name] = type.Field(name)?.Kind switch
            {
                FieldKind.Reference => KeyPart(value, keepType: false),
                FieldKind.GenericReference => KeyPart(value, keepType: true),
                FieldKind.GenericReferenceList or FieldKind.ReferenceList when value is JsonArray list =>
                    new JsonArray(list.Select(v => KeyPart(v, type.Field(name)!.Kind == FieldKind.GenericReferenceList)).ToArray()),
                _ => value?.DeepClone(),
            };
        }

        return result;
    }

    /// <summary>The key of the target of a reference (<c>{$ref, $id, $display, key fields}</c>), or null when it has none.</summary>
    public static JsonObject? OfReference(JsonObject reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        var key = new JsonObject();
        foreach ((string name, JsonNode? value) in reference)
        {
            if (name is not (ObjectNormalizer.RefKey or ObjectNormalizer.IdKey or ObjectNormalizer.DisplayKey))
            {
                key[name] = value?.DeepClone();
            }
        }

        return key.Count == 0 ? null : key;
    }

    /// <summary>A reference used as part of a key: the key of its target, with <c>$ref</c> for generic references.</summary>
    private static JsonNode? KeyPart(JsonNode? value, bool keepType)
    {
        if (value is not JsonObject reference)
        {
            return value?.DeepClone();
        }

        JsonObject? key = OfReference(reference);
        var part = new JsonObject();
        if (keepType && reference[ObjectNormalizer.RefKey] is { } type)
        {
            part[ObjectNormalizer.RefKey] = type.DeepClone();
        }

        if (key is null)
        {
            part[ObjectNormalizer.IdKey] = reference[ObjectNormalizer.IdKey]?.DeepClone();
            return part;
        }

        foreach ((string name, JsonNode? item) in key)
        {
            part[name] = item?.DeepClone();
        }

        return part;
    }

    /// <summary>
    /// A short text for people: the values of a key, outermost first, without empty and repeated parts
    /// (<c>hq / sw1 / eth0</c>; a rack in a location of the same site names the site once).
    /// </summary>
    public static string Text(JsonNode? key)
    {
        var parts = new List<string>();
        Collect(key, parts);
        return parts.Count == 0 ? "–" : string.Join(" / ", parts.Distinct(StringComparer.Ordinal));
    }

    private static void Collect(JsonNode? node, List<string> parts)
    {
        switch (node)
        {
            case JsonObject map:
                foreach ((string name, JsonNode? value) in map)
                {
                    if (name == ObjectNormalizer.IdKey && value is not null)
                    {
                        parts.Add("#" + value.ToJsonString());
                    }
                    else if (name != ObjectNormalizer.RefKey)
                    {
                        Collect(value, parts);
                    }
                }

                break;

            case JsonArray array:
                foreach (JsonNode? item in array)
                {
                    Collect(item, parts);
                }

                break;

            case JsonValue value:
                parts.Add(value.TryGetValue(out string? text) ? text : Convert.ToString(value.ToJsonString(), CultureInfo.InvariantCulture));
                break;
        }
    }
}
