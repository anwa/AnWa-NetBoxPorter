using System.Text.Json;

namespace AnWa.NetBoxPorter.Core.Schema;

/// <summary>
/// The exportable object types of one NetBox instance, read from its OpenAPI schema (<c>/api/schema/</c>). Nothing about
/// endpoints or fields is hard-coded: a type is a list endpoint whose GET returns a paginated list and that accepts POST.
/// </summary>
public sealed class SchemaCatalog
{
    /// <summary>Endpoints that are never exported: tokens are secrets.</summary>
    private static readonly HashSet<string> NeverExported = new(StringComparer.OrdinalIgnoreCase) { "users.tokens" };

    /// <summary>Personal data that selecting the whole app does not include; it can still be selected by endpoint.</summary>
    private static readonly HashSet<string> NotInAppSelection = new(StringComparer.OrdinalIgnoreCase)
    {
        "extras.bookmarks", "extras.notifications", "extras.subscriptions", "extras.table-configs",
    };

    private readonly Dictionary<string, ObjectTypeInfo> _byName;
    private readonly Dictionary<string, ObjectTypeInfo> _byEndpoint;
    private readonly Dictionary<string, ObjectTypeInfo> _byPath;

    private SchemaCatalog(string netBoxVersion, IReadOnlyList<ObjectTypeInfo> types)
    {
        NetBoxVersion = netBoxVersion;
        Types = types;
        _byName = types.ToDictionary(t => t.Name, StringComparer.OrdinalIgnoreCase);
        _byEndpoint = types.ToDictionary(t => t.Endpoint, StringComparer.OrdinalIgnoreCase);
        _byPath = types.ToDictionary(t => t.Path, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>NetBox version from the schema's <c>info.version</c>.</summary>
    public string NetBoxVersion { get; }

    /// <summary>All exportable types, sorted by app and endpoint.</summary>
    public IReadOnlyList<ObjectTypeInfo> Types { get; }

    /// <summary>The apps that have exportable types, sorted.</summary>
    public IReadOnlyList<string> Apps => Types.Select(t => t.App).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();

    /// <summary>The type with this name (<c>dcim.site</c>) or endpoint (<c>dcim.sites</c>).</summary>
    public ObjectTypeInfo? Find(string nameOrEndpoint) =>
        _byName.GetValueOrDefault(nameOrEndpoint.Trim()) ?? _byEndpoint.GetValueOrDefault(nameOrEndpoint.Trim());

    /// <summary>
    /// The selection as a user would type it for <paramref name="chosen"/> types: an app when all types of its app
    /// selection are chosen, otherwise the single endpoints, in catalog order.
    /// </summary>
    public List<string> Selectors(IEnumerable<ObjectTypeInfo> chosen)
    {
        ArgumentNullException.ThrowIfNull(chosen);
        var set = chosen.Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var selectors = new List<string>();
        foreach (IGrouping<string, ObjectTypeInfo> app in Types.GroupBy(t => t.App))
        {
            List<ObjectTypeInfo> inApp = app.Where(t => t.InAppSelection).ToList();
            bool whole = inApp.Count > 0 && inApp.All(t => set.Contains(t.Name));
            if (whole)
            {
                selectors.Add(app.Key);
            }

            selectors.AddRange(app.Where(t => set.Contains(t.Name) && !(whole && t.InAppSelection)).Select(t => t.Endpoint));
        }

        return selectors;
    }

    /// <summary>
    /// The type and ID of a NetBox API object URL such as <c>https://host/netbox/api/dcim/sites/5/</c>, or false when the
    /// URL is not one of an exportable type.
    /// </summary>
    public bool TryParseObjectUrl(string url, out ObjectTypeInfo? type, out long id)
    {
        type = null;
        id = 0;
        int api = url.IndexOf("/api/", StringComparison.Ordinal);
        if (api < 0)
        {
            return false;
        }

        string[] parts = url[(api + 1)..].Split('?', 2)[0].Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 4 || !long.TryParse(parts[3], out id))
        {
            return false;
        }

        type = _byPath.GetValueOrDefault($"{parts[0]}/{parts[1]}/{parts[2]}/");
        return type is not null;
    }

    /// <summary>
    /// Resolves a selection of apps (<c>dcim</c>), endpoints (<c>dcim.sites</c>) or type names (<c>dcim.site</c>) to
    /// types, without duplicates, in catalog order.
    /// </summary>
    /// <exception cref="SchemaException">A selector matches nothing.</exception>
    public IReadOnlyList<ObjectTypeInfo> Select(IEnumerable<string> selectors)
    {
        ArgumentNullException.ThrowIfNull(selectors);
        var selected = new HashSet<ObjectTypeInfo>();
        foreach (string raw in selectors.SelectMany(s => s.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
        {
            if (raw.StartsWith("plugins", StringComparison.OrdinalIgnoreCase))
            {
                throw new SchemaException(L.F($"“{raw}”: plugin endpoints are not supported."));
            }

            if (NeverExported.Contains(raw) || raw.Equals("users.token", StringComparison.OrdinalIgnoreCase))
            {
                throw new SchemaException(L.F($"“{raw}” is never exported, because it contains secrets."));
            }

            if (Find(raw) is { } type)
            {
                selected.Add(type);
                continue;
            }

            List<ObjectTypeInfo> app = Types.Where(t => t.App.Equals(raw, StringComparison.OrdinalIgnoreCase) && t.InAppSelection).ToList();
            if (app.Count == 0)
            {
                throw new SchemaException(L.F($"“{raw}” is neither an app nor an endpoint of this NetBox instance. “netbox-porter endpoints” shows the list."));
            }

            selected.UnionWith(app);
        }

        return Types.Where(selected.Contains).ToList();
    }

    /// <summary>Reads the catalog from the OpenAPI document (JSON).</summary>
    /// <exception cref="SchemaException">The document is not a NetBox OpenAPI schema.</exception>
    public static SchemaCatalog Parse(string json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 256 });
            return Parse(document.RootElement);
        }
        catch (JsonException ex)
        {
            throw new SchemaException(L.T("The OpenAPI schema is not valid JSON."), ex);
        }
    }

    private static SchemaCatalog Parse(JsonElement root)
    {
        if (!root.TryGetProperty("paths", out JsonElement paths) || !root.TryGetProperty("components", out JsonElement components)
            || !components.TryGetProperty("schemas", out JsonElement schemas))
        {
            throw new SchemaException(L.T("The document is not an OpenAPI schema of NetBox (paths or components are missing)."));
        }

        string version = root.TryGetProperty("info", out JsonElement info) && info.TryGetProperty("version", out JsonElement v)
            ? v.GetString() ?? "?"
            : "?";

        // First pass: list endpoints with their item schema and writable request schema.
        var endpoints = new List<(string Path, string App, string Slug, string Item, string Write, JsonElement Get)>();
        foreach (JsonProperty path in paths.EnumerateObject())
        {
            string[] parts = path.Name.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 3 || parts[0] != "api" || parts[1] == "plugins" || path.Name.Contains('{', StringComparison.Ordinal))
            {
                continue;
            }

            if (!path.Value.TryGetProperty("get", out JsonElement get) || !path.Value.TryGetProperty("post", out JsonElement post)
                || ListItemSchema(get, schemas) is not { } item || RequestSchema(post) is not { } write)
            {
                continue;
            }

            if (NeverExported.Contains($"{parts[1]}.{parts[2]}"))
            {
                continue;
            }

            endpoints.Add((path.Name.TrimStart('/'), parts[1], parts[2], item, write, get));
        }

        // Type name per item schema, to resolve Brief*/Nested* references.
        var typeBySchema = endpoints.ToDictionary(e => e.Item, e => $"{e.App}.{e.Item.ToLowerInvariant()}", StringComparer.Ordinal);

        var types = new List<ObjectTypeInfo>();
        foreach (var (path, app, slug, item, write, get) in endpoints)
        {
            if (!schemas.TryGetProperty(item, out JsonElement read) || !schemas.TryGetProperty(write, out JsonElement writable))
            {
                continue;
            }

            string endpoint = $"{app}.{slug}";
            List<FieldInfo> fields = ReadFields(read, writable, typeBySchema)
                .Select(f => WithNestedReferences(f, typeBySchema[item], read, schemas, typeBySchema))
                .ToList();
            types.Add(new ObjectTypeInfo(
                typeBySchema[item],
                app,
                endpoint,
                path,
                item,
                fields,
                ReadParameters(get),
                !NotInAppSelection.Contains(endpoint),
                OmittableFields(read, writable, fields)));
        }

        types.Sort((a, b) => string.CompareOrdinal(a.Endpoint, b.Endpoint));
        return types.Count == 0
            ? throw new SchemaException(L.T("The OpenAPI schema contains no exportable endpoints."))
            : new SchemaCatalog(version, types);
    }

    /// <summary>Item schema of a GET that returns <c>Paginated&lt;Item&gt;List</c>.</summary>
    private static string? ListItemSchema(JsonElement get, JsonElement schemas)
    {
        string? paginated = Ref(Dig(get, "responses", "200", "content", "application/json", "schema"));
        if (paginated is null || !paginated.StartsWith("Paginated", StringComparison.Ordinal) || !schemas.TryGetProperty(paginated, out JsonElement list))
        {
            return null;
        }

        return Ref(Dig(list, "properties", "results", "items"));
    }

    /// <summary>The writable request schema of a POST that accepts one object or a list.</summary>
    private static string? RequestSchema(JsonElement post)
    {
        JsonElement? schema = Dig(post, "requestBody", "content", "application/json", "schema");
        if (schema is not { } body)
        {
            return null;
        }

        if (Ref(body) is { } direct)
        {
            return direct;
        }

        if (body.TryGetProperty("oneOf", out JsonElement oneOf))
        {
            foreach (JsonElement option in oneOf.EnumerateArray())
            {
                if (Ref(option) is { } name)
                {
                    return name;
                }
            }
        }

        return null;
    }

    private static List<FieldInfo> ReadFields(JsonElement read, JsonElement writable, Dictionary<string, string> typeBySchema)
    {
        var fields = new List<FieldInfo>();
        if (!writable.TryGetProperty("properties", out JsonElement properties))
        {
            return fields;
        }

        HashSet<string> required = writable.TryGetProperty("required", out JsonElement req)
            ? req.EnumerateArray().Select(r => r.GetString() ?? string.Empty).ToHashSet(StringComparer.Ordinal)
            : [];
        HashSet<string> names = properties.EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        JsonElement readProperties = read.TryGetProperty("properties", out JsonElement rp) ? rp : default;

        foreach (JsonProperty property in properties.EnumerateObject())
        {
            string name = property.Name;
            JsonElement value = property.Value;
            bool nullable = IsNullable(value);

            // File uploads (device type images, image attachments) need a multipart request and would carry a URL of
            // the source instance into the export; they are left out.
            if (IsBinary(value))
            {
                continue;
            }

            // Generic reference: <name>_type and <name>_id become one field <name>.
            if (name.EndsWith("_type", StringComparison.Ordinal) && names.Contains(name[..^5] + "_id"))
            {
                string baseName = name[..^5];
                fields.Add(new FieldInfo(baseName, FieldKind.GenericReference, null, nullable, required.Contains(name)));
                continue;
            }

            if (name.EndsWith("_id", StringComparison.Ordinal) && names.Contains(name[..^3] + "_type"))
            {
                continue;
            }

            JsonElement readProperty = readProperties.ValueKind == JsonValueKind.Object && readProperties.TryGetProperty(name, out JsonElement r) ? r : value;
            (FieldKind kind, string? target) = name switch
            {
                "tags" => (FieldKind.Tags, "extras.tag"),
                "custom_fields" => (FieldKind.CustomFields, null),
                _ => Classify(readProperty, typeBySchema),
            };
            fields.Add(new FieldInfo(name, kind, target, nullable, required.Contains(name)));
        }

        return fields;
    }

    private static (FieldKind, string?) Classify(JsonElement property, Dictionary<string, string> typeBySchema)
    {
        if (TargetOf(property, typeBySchema) is { } target)
        {
            return (FieldKind.Reference, target);
        }

        if (property.TryGetProperty("type", out JsonElement type) && type.GetString() == "array" && property.TryGetProperty("items", out JsonElement items))
        {
            if (Ref(items) is "GenericObject")
            {
                return (FieldKind.GenericReferenceList, null);
            }

            if (TargetOf(items, typeBySchema) is { } itemTarget)
            {
                return (FieldKind.ReferenceList, itemTarget);
            }
        }

        if (Dig(property, "properties", "value") is not null && Dig(property, "properties", "label") is not null)
        {
            return (FieldKind.Choice, null);
        }

        return (FieldKind.Value, null);
    }

    /// <summary>
    /// Finds bare IDs in the items of a structured list such as the port mappings of front and rear ports: an integer
    /// property <c>rear_port</c> of an item of <c>dcim.frontport</c> points to <c>dcim.rearport</c>, of an item of
    /// <c>dcim.frontporttemplate</c> to <c>dcim.rearporttemplate</c>. Only types of the same app are considered.
    /// </summary>
    private static FieldInfo WithNestedReferences(FieldInfo field, string owner, JsonElement read, JsonElement schemas, Dictionary<string, string> typeBySchema)
    {
        if (field.Kind != FieldKind.Value || Dig(read, "properties", field.Name, "items") is not { } items
            || Ref(items) is not { } itemSchema || !schemas.TryGetProperty(itemSchema, out JsonElement item)
            || !item.TryGetProperty("properties", out JsonElement properties))
        {
            return field;
        }

        string app = owner.Split('.')[0];
        string suffix = owner.EndsWith("template", StringComparison.Ordinal) ? "template" : string.Empty;
        HashSet<string> known = typeBySchema.Values.ToHashSet(StringComparer.Ordinal);
        var references = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (JsonProperty property in properties.EnumerateObject())
        {
            string candidate = $"{app}.{property.Name.Replace("_", string.Empty, StringComparison.Ordinal)}{suffix}";
            if (property.Value.TryGetProperty("type", out JsonElement type) && type.GetString() == "integer" && known.Contains(candidate))
            {
                references[property.Name] = candidate;
            }
        }

        return references.Count == 0 ? field : field with { NestedReferences = references };
    }

    /// <summary>Target type of a reference to <c>Brief&lt;Item&gt;</c> or <c>Nested&lt;Item&gt;</c>.</summary>
    private static string? TargetOf(JsonElement property, Dictionary<string, string> typeBySchema)
    {
        string? name = Ref(property);
        if (name is null)
        {
            return null;
        }

        foreach (string prefix in (string[])["Brief", "Nested", ""])
        {
            if (name.StartsWith(prefix, StringComparison.Ordinal) && typeBySchema.TryGetValue(name[prefix.Length..], out string? type))
            {
                return type;
            }
        }

        return null;
    }

    /// <summary>
    /// Fields of the read schema that are not writable, except <c>id</c> and the objects of generic references (their
    /// display text is written to the reference).
    /// </summary>
    private static List<string> OmittableFields(JsonElement read, JsonElement writable, List<FieldInfo> fields)
    {
        if (!read.TryGetProperty("properties", out JsonElement readProperties))
        {
            return [];
        }

        HashSet<string> keep = fields.Where(f => f.Kind == FieldKind.GenericReference).Select(f => f.Name).Append("id").ToHashSet(StringComparer.Ordinal);
        JsonElement writableProperties = writable.TryGetProperty("properties", out JsonElement wp) ? wp : default;
        return readProperties.EnumerateObject()
            .Select(p => p.Name)
            .Where(name => !keep.Contains(name)
                && (writableProperties.ValueKind != JsonValueKind.Object || !writableProperties.TryGetProperty(name, out _)))
            .ToList();
    }

    private static Dictionary<string, string> ReadParameters(JsonElement get)
    {
        var parameters = new Dictionary<string, string>(StringComparer.Ordinal);
        if (get.TryGetProperty("parameters", out JsonElement list))
        {
            foreach (JsonElement parameter in list.EnumerateArray())
            {
                if (parameter.TryGetProperty("in", out JsonElement place) && place.GetString() == "query"
                    && parameter.TryGetProperty("name", out JsonElement name) && name.GetString() is { } text)
                {
                    JsonElement? schema = Dig(parameter, "schema");
                    JsonElement? scalar = schema is { } s && s.TryGetProperty("items", out JsonElement items) ? items : schema;
                    string type = scalar is { ValueKind: JsonValueKind.Object } t && t.TryGetProperty("type", out JsonElement value) && value.GetString() is { } kind
                        ? kind
                        : "string";
                    parameters[text] = type;
                }
            }
        }

        return parameters;
    }

    private static bool IsBinary(JsonElement property) =>
        property.TryGetProperty("format", out JsonElement format) && format.GetString() == "binary";

    private static bool IsNullable(JsonElement property) =>
        property.TryGetProperty("nullable", out JsonElement nullable) && nullable.ValueKind == JsonValueKind.True;

    /// <summary>Name of the schema a property points to: <c>$ref</c> directly or as the only <c>allOf</c> entry.</summary>
    private static string? Ref(JsonElement? element)
    {
        if (element is not { ValueKind: JsonValueKind.Object } value)
        {
            return null;
        }

        if (value.TryGetProperty("$ref", out JsonElement direct))
        {
            return direct.GetString()?.Split('/')[^1];
        }

        if (value.TryGetProperty("allOf", out JsonElement allOf) && allOf.GetArrayLength() == 1)
        {
            return Ref(allOf[0]);
        }

        return null;
    }

    private static JsonElement? Dig(JsonElement element, params string[] path)
    {
        JsonElement current = element;
        foreach (string key in path)
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(key, out current))
            {
                return null;
            }
        }

        return current;
    }
}
