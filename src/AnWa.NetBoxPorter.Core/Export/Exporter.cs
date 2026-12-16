using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using AnWa.NetBoxPorter.Core.Api;
using AnWa.NetBoxPorter.Core.Schema;

namespace AnWa.NetBoxPorter.Core.Export;

/// <summary>What to export.</summary>
/// <param name="Selectors">Apps, endpoints or type names, as given by the user.</param>
/// <param name="Filters">Query parameters for the list endpoints.</param>
/// <param name="PageSize">Objects per request.</param>
public sealed record ExportRequest(IReadOnlyList<string> Selectors, IReadOnlyList<ExportFilter> Filters, int PageSize = ExportRequest.DefaultPageSize)
{
    public const int DefaultPageSize = 500;
    public const int MaxPageSize = 1000;
}

/// <summary>Progress of an export.</summary>
/// <param name="Type">Object type being read.</param>
/// <param name="TypeIndex">1-based position of the type in the selection.</param>
/// <param name="TypeCount">Number of selected types.</param>
/// <param name="Read">Objects of this type read so far.</param>
/// <param name="Total">Objects of this type in the source, as NetBox reports it.</param>
public sealed record ExportProgress(string Type, int TypeIndex, int TypeCount, int Read, int Total);

/// <summary>Reads the selected object types page by page and builds the export document.</summary>
public sealed class Exporter(NetBoxClient client, SchemaCatalog catalog)
{
    /// <summary>The types a request selects.</summary>
    public IReadOnlyList<ObjectTypeInfo> Resolve(ExportRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return catalog.Select(request.Selectors);
    }

    /// <summary>
    /// Checks the filters against the selection: a scoped filter must name a selected type, and an unscoped filter must
    /// be known to at least one selected endpoint. Returns warnings for endpoints that ignore an unscoped filter.
    /// </summary>
    /// <exception cref="SchemaException">A filter cannot apply to anything.</exception>
    public static IReadOnlyList<string> CheckFilters(IReadOnlyList<ObjectTypeInfo> types, IReadOnlyList<ExportFilter> filters, SchemaCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(types);
        ArgumentNullException.ThrowIfNull(filters);
        ArgumentNullException.ThrowIfNull(catalog);
        var warnings = new List<string>();
        foreach (ExportFilter filter in filters)
        {
            if (filter.Scope is not null)
            {
                ObjectTypeInfo scoped = catalog.Find(filter.Scope) is { } t && types.Contains(t)
                    ? t
                    : throw new SchemaException($"Filter „{filter}“: „{filter.Scope}“ ist nicht ausgewählt.");
                if (!scoped.FilterParameters.TryGetValue(filter.Name, out string? expected))
                {
                    throw new SchemaException($"Filter „{filter}“: {scoped.Endpoint} kennt den Filter „{filter.Name}“ nicht.");
                }

                if (!scoped.AcceptsFilter(filter.Name, filter.Value))
                {
                    throw new SchemaException($"Filter „{filter}“: {scoped.Endpoint} erwartet für „{filter.Name}“ einen Wert vom Typ {expected}.");
                }

                continue;
            }

            List<ObjectTypeInfo> ignoring = types.Where(t => !t.AcceptsFilter(filter.Name, filter.Value)).ToList();
            if (ignoring.Count == types.Count)
            {
                throw new SchemaException($"Filter „{filter}“: kein ausgewählter Endpunkt kennt den Filter „{filter.Name}“ mit einem solchen Wert.");
            }

            if (ignoring.Count > 0)
            {
                warnings.Add($"Filter „{filter}“ gilt nicht für {string.Join(", ", ignoring.Select(t => t.Endpoint))}; dort wird ungefiltert exportiert.");
            }
        }

        return warnings;
    }

    public async Task<ExportDocument> ExportAsync(
        ExportRequest request,
        string profileName,
        string toolVersion,
        IProgress<ExportProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.PageSize is < 1 or > ExportRequest.MaxPageSize)
        {
            throw new ArgumentOutOfRangeException(nameof(request), $"PageSize must be between 1 and {ExportRequest.MaxPageSize}.");
        }

        IReadOnlyList<ObjectTypeInfo> types = Resolve(request);
        CheckFilters(types, request.Filters, catalog);

        var document = new ExportDocument(new ExportHeader(
            toolVersion,
            profileName,
            catalog.NetBoxVersion,
            DateTimeOffset.Now,
            request.Selectors.SelectMany(s => s.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).ToList(),
            request.Filters.Select(f => f.ToString()).ToList()));
        var normalizer = new ObjectNormalizer(catalog);

        for (int index = 0; index < types.Count; index++)
        {
            ObjectTypeInfo type = types[index];
            List<JsonObject> objects = document.ObjectsOf(type.Name);
            int offset = 0;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ListPage page = await client.GetListPageAsync(BuildQuery(type, request, offset), cancellationToken).ConfigureAwait(false);
                foreach (JsonElement item in page.Results)
                {
                    objects.Add(normalizer.Normalize(item, type));
                }

                offset += page.Results.Count;
                progress?.Report(new ExportProgress(type.Name, index + 1, types.Count, objects.Count, page.Count));
                if (page.Results.Count == 0 || offset >= page.Count)
                {
                    break;
                }
            }

            objects.Sort((a, b) => IdOf(a).CompareTo(IdOf(b)));
        }

        return document;
    }

    /// <summary>The list query of one page: filters, ordering by ID for stable paging, and omitted read-only fields.</summary>
    public static string BuildQuery(ObjectTypeInfo type, ExportRequest request, int offset)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(request);
        var query = new StringBuilder(type.Path);
        query.Append(CultureInfo.InvariantCulture, $"?limit={request.PageSize}&offset={offset}&ordering=id");
        if (type.SupportsOmit && type.OmittableFields.Count > 0)
        {
            query.Append("&omit=").Append(Uri.EscapeDataString(string.Join(",", type.OmittableFields)));
        }

        foreach (ExportFilter filter in request.Filters)
        {
            bool applies = filter.Scope is null
                ? type.AcceptsFilter(filter.Name, filter.Value)
                : filter.Scope.Equals(type.Endpoint, StringComparison.OrdinalIgnoreCase) || filter.Scope.Equals(type.Name, StringComparison.OrdinalIgnoreCase);
            if (applies)
            {
                query.Append('&').Append(Uri.EscapeDataString(filter.Name)).Append('=').Append(Uri.EscapeDataString(filter.Value));
            }
        }

        return query.ToString();
    }

    private static long IdOf(JsonObject item) =>
        item[ObjectNormalizer.IdKey] is JsonValue value && value.TryGetValue(out long id) ? id : long.MaxValue;
}
