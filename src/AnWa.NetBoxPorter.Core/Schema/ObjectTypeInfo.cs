namespace AnWa.NetBoxPorter.Core.Schema;

/// <summary>How a field is read from NetBox and written to an export file.</summary>
public enum FieldKind
{
    /// <summary>Text, number, boolean, date or structured JSON; written unchanged (nested NetBox objects become references).</summary>
    Value,

    /// <summary>A choice, read as <c>{value, label}</c> and written as the value.</summary>
    Choice,

    /// <summary>A reference to one object of <see cref="FieldInfo.TargetType"/>.</summary>
    Reference,

    /// <summary>A list of references to objects of <see cref="FieldInfo.TargetType"/>.</summary>
    ReferenceList,

    /// <summary>A generic reference: <c>&lt;name&gt;_type</c> and <c>&lt;name&gt;_id</c> in NetBox, one reference in the file.</summary>
    GenericReference,

    /// <summary>A list of generic references such as cable terminations (<c>object_type</c>, <c>object_id</c>).</summary>
    GenericReferenceList,

    /// <summary>Tags, written as a list of slugs.</summary>
    Tags,

    /// <summary>Custom field values.</summary>
    CustomFields,
}

/// <summary>A writable field of an object type, from the OpenAPI schema.</summary>
/// <param name="Name">Field name in the file; for a generic reference the name without <c>_type</c>/<c>_id</c>.</param>
/// <param name="Kind">How the field is converted.</param>
/// <param name="TargetType">Object type of a reference, for example <c>dcim.site</c>; null for other kinds.</param>
/// <param name="Nullable">The field accepts null.</param>
/// <param name="Required">The field is required when an object is created.</param>
/// <param name="NestedReferences">
/// For a <see cref="FieldKind.Value"/> list of objects: properties of the items that hold a bare ID of another type,
/// for example <c>rear_port</c> in the port mappings of a front port (property name to type name).
/// </param>
public sealed record FieldInfo(string Name, FieldKind Kind, string? TargetType, bool Nullable, bool Required,
    IReadOnlyDictionary<string, string>? NestedReferences = null);

/// <summary>An object type with its list endpoint, from the OpenAPI schema.</summary>
/// <param name="Name">Type name <c>&lt;app&gt;.&lt;model&gt;</c>, for example <c>dcim.site</c>.</param>
/// <param name="App">NetBox app, for example <c>dcim</c>.</param>
/// <param name="Endpoint">Endpoint name <c>&lt;app&gt;.&lt;endpoint&gt;</c>, for example <c>dcim.sites</c>.</param>
/// <param name="Path">List path relative to the base URL, for example <c>api/dcim/sites/</c>.</param>
/// <param name="SchemaName">Name of the read schema in the OpenAPI document, for example <c>Site</c>.</param>
/// <param name="Fields">Writable fields in schema order.</param>
/// <param name="FilterParameters">Query parameters the list endpoint accepts, with the type of one value (<c>string</c>, <c>integer</c>, <c>number</c>, <c>boolean</c>).</param>
/// <param name="InAppSelection">Selecting the whole app includes this type; false for personal data such as bookmarks.</param>
/// <param name="OmittableFields">Read-only fields of the read schema that an export does not need (counters, <c>config_context</c>, …).</param>
public sealed record ObjectTypeInfo(
    string Name,
    string App,
    string Endpoint,
    string Path,
    string SchemaName,
    IReadOnlyList<FieldInfo> Fields,
    IReadOnlyDictionary<string, string> FilterParameters,
    bool InAppSelection,
    IReadOnlyList<string> OmittableFields)
{
    /// <summary>The list endpoint accepts <c>omit</c> to leave out fields such as <c>config_context</c>.</summary>
    public bool SupportsOmit => FilterParameters.ContainsKey("omit");

    /// <summary>The endpoint knows the query parameter and the value has its type (an ID filter takes no slug).</summary>
    public bool AcceptsFilter(string name, string value)
    {
        if (!FilterParameters.TryGetValue(name, out string? type))
        {
            return false;
        }

        return type switch
        {
            "integer" => long.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out _),
            "number" => double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _),
            "boolean" => value is "true" or "false" or "True" or "False",
            _ => true,
        };
    }

    public FieldInfo? Field(string name) => Fields.FirstOrDefault(f => f.Name == name);

    public override string ToString() => Name;
}
