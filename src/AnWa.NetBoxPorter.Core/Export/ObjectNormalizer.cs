using System.Text.Json;
using System.Text.Json.Nodes;

using AnWa.NetBoxPorter.Core.Keys;
using AnWa.NetBoxPorter.Core.Schema;

namespace AnWa.NetBoxPorter.Core.Export;

/// <summary>
/// Converts an object as the NetBox API returns it into its form in an export file: writable fields only, choices as
/// values, tags as slugs, and every nested NetBox object as a reference (<c>$ref</c>, <c>$id</c>, <c>$display</c> and
/// the natural key from <paramref name="keys"/>). See <c>docs/file-format.md</c>.
/// </summary>
public sealed class ObjectNormalizer(SchemaCatalog catalog, IReferenceKeys? keys = null)
{
    public const string RefKey = "$ref";
    public const string IdKey = "$id";
    public const string DisplayKey = "$display";

    public JsonObject Normalize(JsonElement source, ObjectTypeInfo type)
    {
        ArgumentNullException.ThrowIfNull(type);
        var result = new JsonObject();
        if (source.TryGetProperty("id", out JsonElement id))
        {
            result[IdKey] = JsonValue.Create(id.GetInt64());
        }

        foreach (FieldInfo field in type.Fields)
        {
            switch (field.Kind)
            {
                case FieldKind.GenericReference:
                    if (source.TryGetProperty(field.Name + "_type", out _))
                    {
                        result[field.Name] = GenericReference(source, field.Name);
                    }

                    break;

                case FieldKind.Tags:
                    if (source.TryGetProperty(field.Name, out JsonElement tags) && tags.ValueKind == JsonValueKind.Array)
                    {
                        result[field.Name] = new JsonArray(tags.EnumerateArray().Select(Tag).ToArray());
                    }

                    break;

                case FieldKind.Choice:
                    if (source.TryGetProperty(field.Name, out JsonElement choice))
                    {
                        result[field.Name] = choice.ValueKind == JsonValueKind.Object && choice.TryGetProperty("value", out JsonElement value)
                            ? Convert(value)
                            : Convert(choice);
                    }

                    break;

                default:
                    if (source.TryGetProperty(field.Name, out JsonElement element))
                    {
                        result[field.Name] = field.NestedReferences is { } nested && element.ValueKind == JsonValueKind.Array
                            ? new JsonArray(element.EnumerateArray().Select(item => ConvertWithIds(item, nested)).ToArray())
                            : Convert(element);
                    }

                    break;
            }
        }

        return result;
    }

    /// <summary><c>&lt;name&gt;_type</c> + <c>&lt;name&gt;_id</c> (and the object <c>&lt;name&gt;</c> for its display text).</summary>
    private JsonNode? GenericReference(JsonElement source, string name)
    {
        if (!source.TryGetProperty(name + "_type", out JsonElement type) || type.ValueKind != JsonValueKind.String
            || !source.TryGetProperty(name + "_id", out JsonElement id) || id.ValueKind != JsonValueKind.Number)
        {
            return null;
        }

        JsonElement? target = source.TryGetProperty(name, out JsonElement t) && t.ValueKind == JsonValueKind.Object ? t : null;
        return Reference(type.GetString()!, id.GetInt64(), target);
    }

    /// <summary>Converts a value recursively; nested NetBox objects become references.</summary>
    internal JsonNode? Convert(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                if (element.TryGetProperty("url", out JsonElement url) && url.ValueKind == JsonValueKind.String
                    && catalog.TryParseObjectUrl(url.GetString()!, out ObjectTypeInfo? type, out long id))
                {
                    return Reference(type!.Name, id, element);
                }

                // Generic object of cable terminations and similar lists.
                if (element.TryGetProperty("object_type", out JsonElement objectType) && objectType.ValueKind == JsonValueKind.String
                    && element.TryGetProperty("object_id", out JsonElement objectId) && objectId.ValueKind == JsonValueKind.Number)
                {
                    JsonElement? target = element.TryGetProperty("object", out JsonElement o) && o.ValueKind == JsonValueKind.Object ? o : null;
                    return Reference(objectType.GetString()!, objectId.GetInt64(), target);
                }

                var map = new JsonObject();
                foreach (JsonProperty property in element.EnumerateObject())
                {
                    if (property.Name is not ("url" or "display_url"))
                    {
                        map[property.Name] = Convert(property.Value);
                    }
                }

                return map;

            case JsonValueKind.Array:
                return new JsonArray(element.EnumerateArray().Select(Convert).ToArray());

            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                return null;

            default:
                return JsonNode.Parse(element.GetRawText());
        }
    }

    /// <summary>Converts an item of a structured list and turns the bare IDs named in <paramref name="nested"/> into references.</summary>
    private JsonNode? ConvertWithIds(JsonElement item, IReadOnlyDictionary<string, string> nested)
    {
        JsonNode? converted = Convert(item);
        if (converted is JsonObject map)
        {
            foreach ((string property, string type) in nested)
            {
                if (item.TryGetProperty(property, out JsonElement id) && id.ValueKind == JsonValueKind.Number && id.TryGetInt64(out long value))
                {
                    map[property] = Reference(type, value, null);
                }
            }
        }

        return converted;
    }

    /// <summary>A tag is written as its slug; the tag is still recorded as referenced, for dependencies.</summary>
    private JsonNode? Tag(JsonElement tag)
    {
        if (tag.ValueKind != JsonValueKind.Object || !tag.TryGetProperty("slug", out JsonElement slug))
        {
            return Convert(tag);
        }

        if (tag.TryGetProperty("id", out JsonElement id) && id.TryGetInt64(out long value))
        {
            keys?.KeyOf(new ObjectRef("extras.tag", value), tag);
        }

        return JsonValue.Create(slug.GetString());
    }

    private JsonObject Reference(string type, long id, JsonElement? target)
    {
        var reference = new JsonObject { [RefKey] = type, [IdKey] = id };
        JsonObject? key = keys?.KeyOf(new ObjectRef(type, id), target);
        if (target is { } nested)
        {
            if (nested.TryGetProperty("display", out JsonElement display) && display.ValueKind == JsonValueKind.String)
            {
                reference[DisplayKey] = display.GetString();
            }
        }

        if (key is not null)
        {
            foreach ((string name, JsonNode? value) in key)
            {
                reference[name] = value?.DeepClone();
            }
        }

        return reference;
    }
}
