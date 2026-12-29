namespace AnWa.NetBoxPorter.Core.Export;

/// <summary>
/// A NetBox query parameter passed to the list endpoints: <c>site=hq</c> applies to every selected endpoint that knows
/// <c>site</c>; <c>dcim.devices:site=hq</c> applies only to that endpoint (or type).
/// </summary>
/// <param name="Scope">Endpoint or type the filter is limited to, or null.</param>
/// <param name="Name">Query parameter name.</param>
/// <param name="Value">Query parameter value.</param>
public sealed record ExportFilter(string? Scope, string Name, string Value)
{
    /// <summary>Parameters the export sets itself.</summary>
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "limit", "offset", "ordering", "omit", "fields", "brief", "format", "exclude",
    };

    /// <summary>Parses <c>[scope:]name=value</c>.</summary>
    /// <exception cref="FormatException">The text has no <c>=</c>, an empty name or a reserved name.</exception>
    public static ExportFilter Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string value = text.Trim();
        string? scope = null;
        int equals = value.IndexOf('=', StringComparison.Ordinal);
        int colon = value.IndexOf(':', StringComparison.Ordinal);
        if (colon > 0 && (equals < 0 || colon < equals))
        {
            scope = value[..colon].Trim();
            value = value[(colon + 1)..];
            equals = value.IndexOf('=', StringComparison.Ordinal);
        }

        string name = equals > 0 ? value[..equals].Trim() : string.Empty;
        if (name.Length == 0)
        {
            throw new FormatException(L.F($"Filter “{text}”: expected is name=value or endpoint:name=value, e.g. site=hq."));
        }

        if (Reserved.Contains(name))
        {
            throw new FormatException(L.F($"Filter “{text}”: NetBoxPorter sets “{name}” itself."));
        }

        return new ExportFilter(scope, name, value[(equals + 1)..].Trim());
    }

    public override string ToString() => Scope is null ? $"{Name}={Value}" : $"{Scope}:{Name}={Value}";
}
