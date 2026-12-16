using System.Text.Json.Nodes;

using AnWa.NetBoxPorter.Core.Export;
using AnWa.NetBoxPorter.Core.Schema;

namespace AnWa.NetBoxPorter.Core.Import;

/// <summary>A reference of an object cannot be resolved to an object of the target. The message is meant for the user.</summary>
internal sealed class UnresolvedReferenceException(string message) : Exception(message);

/// <summary>
/// Turns an object of an export file into the request body NetBox expects: references become target IDs, generic
/// references <c>&lt;name&gt;_type</c> and <c>&lt;name&gt;_id</c>, tags tag IDs and cable terminations
/// <c>{object_type, object_id}</c>. The reverse of <see cref="ObjectNormalizer"/>.
/// </summary>
/// <param name="resolve">The target ID of a reference object (<c>$ref</c>, <c>$id</c>, key); throws <see cref="UnresolvedReferenceException"/>.</param>
/// <param name="resolveTag">The target ID of a tag slug; throws <see cref="UnresolvedReferenceException"/>.</param>
internal sealed class PayloadBuilder(Func<JsonObject, long> resolve, Func<string, long> resolveTag)
{
    /// <summary>The body for the fields of <paramref name="source"/> that <paramref name="include"/> accepts.</summary>
    /// <param name="type">Type of the object.</param>
    /// <param name="source">The object as in the export file.</param>
    /// <param name="include">Which top-level fields to write.</param>
    /// <param name="customFields">Which custom fields to write; null for all.</param>
    public JsonObject Build(ObjectTypeInfo type, JsonObject source, Func<string, bool> include, IReadOnlySet<string>? customFields = null)
    {
        var body = new JsonObject();
        foreach ((string name, JsonNode? value) in source)
        {
            if (name == ObjectNormalizer.IdKey || type.Field(name) is not { } field || !include(name))
            {
                continue;
            }

            switch (field.Kind)
            {
                case FieldKind.GenericReference:
                    if (value is JsonObject reference && reference[ObjectNormalizer.RefKey] is JsonValue refType)
                    {
                        body[name + "_type"] = refType.GetValue<string>();
                        body[name + "_id"] = resolve(reference);
                    }
                    else
                    {
                        body[name + "_type"] = null;
                        body[name + "_id"] = null;
                    }

                    break;

                case FieldKind.GenericReferenceList when value is JsonArray items:
                    body[name] = new JsonArray(items.Select(Termination).ToArray());
                    break;

                case FieldKind.Tags when value is JsonArray tags:
                    body[name] = new JsonArray(tags.Select(t => t is JsonValue v && v.TryGetValue(out string? slug)
                        ? JsonValue.Create(resolveTag(slug))
                        : Write(t)).ToArray());
                    break;

                case FieldKind.CustomFields when value is JsonObject custom:
                    var values = new JsonObject();
                    foreach ((string customName, JsonNode? customValue) in custom)
                    {
                        if (customFields is null || customFields.Contains(customName))
                        {
                            values[customName] = Write(customValue);
                        }
                    }

                    body[name] = values;
                    break;

                default:
                    body[name] = Write(value);
                    break;
            }
        }

        return body;
    }

    /// <summary>A value with every reference object replaced by the target ID.</summary>
    private JsonNode? Write(JsonNode? node) => node switch
    {
        JsonObject map when map.ContainsKey(ObjectNormalizer.RefKey) => JsonValue.Create(resolve(map)),
        JsonObject map => new JsonObject(map.Select(p => KeyValuePair.Create(p.Key, Write(p.Value)))),
        JsonArray array => new JsonArray(array.Select(Write).ToArray()),
        _ => node?.DeepClone(),
    };

    private JsonNode? Termination(JsonNode? item) =>
        item is JsonObject reference && reference[ObjectNormalizer.RefKey] is JsonValue refType
            ? new JsonObject { ["object_type"] = refType.GetValue<string>(), ["object_id"] = resolve(reference) }
            : Write(item);
}
