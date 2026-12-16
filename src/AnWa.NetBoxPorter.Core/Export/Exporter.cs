using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using AnWa.NetBoxPorter.Core.Api;
using AnWa.NetBoxPorter.Core.Keys;
using AnWa.NetBoxPorter.Core.Schema;

namespace AnWa.NetBoxPorter.Core.Export;

/// <summary>What to export.</summary>
/// <param name="Selectors">Apps, endpoints or type names, as given by the user.</param>
/// <param name="Filters">Query parameters for the list endpoints.</param>
/// <param name="PageSize">Objects per request.</param>
/// <param name="WithDependencies">Adds every object the selected objects reference, transitively.</param>
public sealed record ExportRequest(
    IReadOnlyList<string> Selectors,
    IReadOnlyList<ExportFilter> Filters,
    int PageSize = ExportRequest.DefaultPageSize,
    bool WithDependencies = false)
{
    public const int DefaultPageSize = 500;
    public const int MaxPageSize = 1000;
}

/// <summary>Phase of an export.</summary>
public enum ExportPhase
{
    /// <summary>Reading the selected endpoints.</summary>
    Reading,

    /// <summary>Reading referenced objects as dependencies.</summary>
    Dependencies,

    /// <summary>Reading the natural keys of referenced objects.</summary>
    Keys,
}

/// <summary>Progress of an export.</summary>
/// <param name="Type">Object type being read.</param>
/// <param name="TypeIndex">1-based position of the type in the selection.</param>
/// <param name="TypeCount">Number of selected types.</param>
/// <param name="Read">Objects of this type read so far.</param>
/// <param name="Total">Objects of this type in the source, as NetBox reports it.</param>
/// <param name="Phase">Phase of the export; in the later phases <paramref name="Type"/> may be empty.</param>
public sealed record ExportProgress(string Type, int TypeIndex, int TypeCount, int Read, int Total, ExportPhase Phase = ExportPhase.Reading);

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
            request.Filters.Select(f => f.ToString()).ToList(),
            request.WithDependencies));

        // Phase 1: read the selection. The raw objects are kept until the keys of their references are known.
        var raw = new Dictionary<string, Dictionary<long, JsonElement>>(StringComparer.Ordinal);
        for (int index = 0; index < types.Count; index++)
        {
            ObjectTypeInfo type = types[index];
            document.ObjectsOf(type.Name);
            Dictionary<long, JsonElement> objects = Objects(raw, type.Name);
            int offset = 0;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ListPage page = await client.GetListPageAsync(BuildQuery(type, request, offset), cancellationToken).ConfigureAwait(false);
                foreach (JsonElement item in page.Results)
                {
                    if (item.TryGetProperty("id", out JsonElement id) && id.TryGetInt64(out long value))
                    {
                        objects[value] = item;
                    }
                }

                offset += page.Results.Count;
                progress?.Report(new ExportProgress(type.Name, index + 1, types.Count, objects.Count, page.Count));
                if (page.Results.Count == 0 || offset >= page.Count)
                {
                    break;
                }
            }
        }

        // A first pass of the normalizer records every reference.
        var keys = new KeyResolver(client, catalog);
        var collector = new ObjectNormalizer(catalog, keys);
        foreach ((string type, Dictionary<long, JsonElement> objects) in raw)
        {
            ObjectTypeInfo info = catalog.Find(type)!;
            foreach (JsonElement item in objects.Values)
            {
                keys.AddSource(type, item);
                collector.Normalize(item, info);
            }
        }

        // Phase 2: add referenced objects until nothing new is referenced.
        if (request.WithDependencies)
        {
            await AddDependenciesAsync(raw, keys, collector, document, progress, cancellationToken).ConfigureAwait(false);
        }

        // Phase 3: the keys of all references, then the final objects.
        progress?.Report(new ExportProgress(string.Empty, 0, 0, keys.Referenced.Count, keys.Referenced.Count, ExportPhase.Keys));
        await keys.ResolveAsync(cancellationToken).ConfigureAwait(false);
        var normalizer = new ObjectNormalizer(catalog, keys);
        foreach ((string type, Dictionary<long, JsonElement> objects) in raw)
        {
            ObjectTypeInfo info = catalog.Find(type)!;
            document.ObjectsOf(type).AddRange(objects.OrderBy(o => o.Key).Select(o => normalizer.Normalize(o.Value, info)));
        }

        int unavailable = keys.Unavailable.Count;
        if (unavailable > 0)
        {
            string examples = string.Join(", ", keys.Unavailable.Take(5));
            document.Warnings.Add($"{unavailable} referenzierte Objekte konnten nicht gelesen werden (gelöscht, ohne Berechtigung oder unbekannter Typ), z. B. {examples}; "
                + "ihre Referenzen enthalten nur die Quell-ID.");
        }

        return document;
    }

    /// <summary>
    /// Apps whose objects are not added as dependencies: users, groups, owners and permissions are accounts and rights,
    /// not data an object needs. References to them keep their natural key; they can still be selected explicitly.
    /// </summary>
    public static readonly IReadOnlySet<string> AppsNotFollowed = new HashSet<string>(StringComparer.Ordinal) { "users" };

    /// <summary>Reads referenced objects of exportable types that are not in the export yet, until the export is closed.</summary>
    private async Task AddDependenciesAsync(
        Dictionary<string, Dictionary<long, JsonElement>> raw,
        KeyResolver keys,
        ObjectNormalizer collector,
        ExportDocument document,
        IProgress<ExportProgress>? progress,
        CancellationToken cancellationToken)
    {
        var done = new HashSet<ObjectRef>();
        var skipped = new SortedDictionary<string, int>(StringComparer.Ordinal);
        while (true)
        {
            List<ObjectRef> missing = keys.Referenced
                .Where(r => !done.Contains(r) && !(raw.TryGetValue(r.Type, out var objects) && objects.ContainsKey(r.Id)) && catalog.Find(r.Type) is not null)
                .ToList();
            List<ObjectRef> notFollowed = missing.Where(r => AppsNotFollowed.Contains(catalog.Find(r.Type)!.App)).ToList();
            done.UnionWith(notFollowed);
            missing.RemoveAll(notFollowed.Contains);
            foreach (IGrouping<string, ObjectRef> group in notFollowed.GroupBy(r => r.Type))
            {
                skipped[group.Key] = skipped.GetValueOrDefault(group.Key) + group.Count();
            }

            if (missing.Count == 0)
            {
                if (skipped.Count > 0)
                {
                    document.Warnings.Add("Nicht als Abhängigkeit exportiert (nur als Referenz mit Schlüssel): "
                        + string.Join(", ", skipped.Select(s => $"{s.Value} × {s.Key}")) + ". Bei Bedarf ausdrücklich auswählen.");
                }

                return;
            }

            done.UnionWith(missing);
            var added = new List<(ObjectTypeInfo Type, JsonElement Item)>();
            foreach (IGrouping<string, ObjectRef> group in missing.GroupBy(m => m.Type))
            {
                ObjectTypeInfo type = catalog.Find(group.Key)!;
                Dictionary<long, JsonElement> objects = Objects(raw, type.Name);
                foreach (ObjectRef[] batch in group.Chunk(KeyResolver.BatchSize))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    ListPage page;
                    try
                    {
                        page = await client.GetListPageAsync(KeyResolver.ByIdQuery(type, batch.Select(b => b.Id).ToList(), null, omitReadOnly: true), cancellationToken)
                            .ConfigureAwait(false);
                    }
                    catch (NetBoxApiException ex) when (ex.StatusCode is 403 or 404)
                    {
                        document.Warnings.Add($"Abhängigkeiten vom Typ {type.Name} können nicht gelesen werden: {ex.Message}");
                        continue;
                    }

                    foreach (JsonElement item in page.Results)
                    {
                        if (item.TryGetProperty("id", out JsonElement id) && id.TryGetInt64(out long value) && objects.TryAdd(value, item))
                        {
                            added.Add((type, item));
                            document.Dependencies[type.Name] = document.Dependencies.GetValueOrDefault(type.Name) + 1;
                        }
                    }
                }

                progress?.Report(new ExportProgress(type.Name, 0, 0, document.Dependencies.GetValueOrDefault(type.Name), document.Dependencies.GetValueOrDefault(type.Name), ExportPhase.Dependencies));
            }

            foreach ((ObjectTypeInfo type, JsonElement item) in added)
            {
                keys.AddSource(type.Name, item);
                collector.Normalize(item, type);
            }
        }
    }

    private static Dictionary<long, JsonElement> Objects(Dictionary<string, Dictionary<long, JsonElement>> raw, string type)
    {
        if (!raw.TryGetValue(type, out Dictionary<long, JsonElement>? objects))
        {
            objects = [];
            raw[type] = objects;
        }

        return objects;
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

}
