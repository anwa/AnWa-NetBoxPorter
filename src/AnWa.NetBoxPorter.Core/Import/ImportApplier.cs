using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

using AnWa.NetBoxPorter.Core.Api;
using AnWa.NetBoxPorter.Core.Export;
using AnWa.NetBoxPorter.Core.Keys;
using AnWa.NetBoxPorter.Core.Schema;

namespace AnWa.NetBoxPorter.Core.Import;

/// <summary>
/// Applies an import plan to the target: creates and updates the objects in the order of the plan, then sets the
/// deferred fields in a second step. An object whose reference cannot be resolved, or that NetBox rejects, fails; the
/// objects that depend on it fail too, all others are still imported. Nothing is ever deleted.
/// </summary>
public sealed class ImportApplier(NetBoxClient client, SchemaCatalog catalog)
{
    /// <summary>
    /// Components that NetBox creates from the templates of a device type or module type. When the device or module
    /// is created by the import, such a component already exists and is updated instead of created.
    /// </summary>
    public static readonly IReadOnlySet<string> AutoCreatedComponentTypes = new HashSet<string>(StringComparer.Ordinal)
    {
        "dcim.consoleport", "dcim.consoleserverport", "dcim.powerport", "dcim.poweroutlet", "dcim.interface",
        "dcim.frontport", "dcim.rearport", "dcim.devicebay", "dcim.modulebay", "dcim.inventoryitem",
    };

    private static readonly HashSet<string> ComponentParents = new(StringComparer.Ordinal) { "dcim.device", "dcim.module" };

    /// <param name="plan">A plan of <see cref="ImportPlanner"/>, made against the same target just before.</param>
    /// <param name="skipErrors">Import the objects without errors when the plan has errors; otherwise such a plan is refused.</param>
    /// <param name="progress">Receives the progress of both steps.</param>
    /// <param name="cancellationToken">Stops before the next request; the result names what was done.</param>
    public async Task<ImportResult> ApplyAsync(
        ImportPlan plan,
        bool skipErrors = false,
        IProgress<ApplyProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        PlanContext context = plan.Context ?? throw new ArgumentException("The plan was not made by ImportPlanner.", nameof(plan));
        if (plan.HasErrors && !skipErrors)
        {
            throw new InvalidOperationException("The plan has errors.");
        }

        var result = new ImportResult(plan);
        var results = new Dictionary<PlanEntry, ApplyEntry>();
        foreach (PlanEntry entry in plan.Entries)
        {
            var applied = new ApplyEntry(entry);
            switch (entry.Action)
            {
                case PlanAction.Unchanged:
                    applied.Outcome = ApplyOutcome.Unchanged;
                    applied.Done = true;
                    break;
                case PlanAction.Skip:
                    applied.Outcome = ApplyOutcome.Skipped;
                    applied.Messages.AddRange(entry.Messages);
                    applied.Done = true;
                    break;
                case PlanAction.Error:
                    applied.Messages.AddRange(entry.Messages);
                    applied.Done = true;
                    break;
            }

            results[entry] = applied;
            result.Entries.Add(applied);
        }

        var run = new Run(client, catalog, context, results);
        List<PlanEntry> ordered = plan.Entries.Where(e => e.Step > 0).OrderBy(e => e.Step).ToList();
        List<PlanEntry> second = ordered.Where(e => e.Deferred.Count > 0).ToList();
        ApplyEntry? current = null;
        try
        {
            for (int i = 0; i < ordered.Count; i++)
            {
                PlanEntry entry = ordered[i];
                progress?.Report(new ApplyProgress(1, entry.Type, i, ordered.Count));
                cancellationToken.ThrowIfCancellationRequested();
                current = results[entry];
                await Attempt(current, () => run.FirstStepAsync(entry, current, cancellationToken)).ConfigureAwait(false);
                current.Done = true;
            }

            current = null;
            for (int i = 0; i < second.Count; i++)
            {
                PlanEntry entry = second[i];
                progress?.Report(new ApplyProgress(2, entry.Type, i, second.Count));
                cancellationToken.ThrowIfCancellationRequested();
                ApplyEntry applied = results[entry];
                if (applied.Outcome is ApplyOutcome.Created or ApplyOutcome.Updated)
                {
                    await Attempt(applied, () => run.SecondStepAsync(entry, applied, cancellationToken), "Zweiter Schritt: ").ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            result.Cancelled = true;
        }
        catch (NetBoxConnectionException ex)
        {
            result.AbortReason = ex.Message;
            current?.Messages.Add("Die Verbindung ist bei diesem Objekt abgebrochen; ob NetBox es geschrieben hat, ist unbekannt.");
        }
        catch (NetBoxApiException ex) when (ex.StatusCode == 401)
        {
            result.AbortReason = ex.Message;
        }

        if (result.Cancelled || result.AbortReason is not null)
        {
            foreach (ApplyEntry applied in result.Entries.Where(e => !e.Done))
            {
                applied.Messages.Add(result.Cancelled ? "Nicht ausgeführt: der Import wurde abgebrochen." : "Nicht ausgeführt: der Import wurde vorzeitig beendet.");
            }

            foreach (ApplyEntry applied in result.Entries.Where(e => e.Done && e.Plan.Deferred.Count > 0 && e.Outcome is ApplyOutcome.Created or ApplyOutcome.Updated
                && !e.Messages.Any(m => m.StartsWith("Zweiter Schritt", StringComparison.Ordinal))))
            {
                applied.Messages.Add($"Zweiter Schritt nicht ausgeführt: {string.Join(", ", applied.Plan.Deferred)} fehlt noch.");
            }
        }

        return result;
    }

    /// <summary>Runs one request; a rejected request or an unresolvable reference fails only this object.</summary>
    private static async Task Attempt(ApplyEntry applied, Func<Task> action, string prefix = "")
    {
        try
        {
            await action().ConfigureAwait(false);
        }
        catch (UnresolvedReferenceException ex)
        {
            applied.Fail(prefix + ex.Message);
        }
        catch (NetBoxApiException ex) when (ex.StatusCode != 401)
        {
            applied.Fail(prefix + ex.Message);
        }
    }

    /// <summary>The state of one run: created objects and how references resolve.</summary>
    private sealed class Run
    {
        private readonly NetBoxClient _client;
        private readonly SchemaCatalog _catalog;
        private readonly PlanContext _context;
        private readonly Dictionary<PlanEntry, ApplyEntry> _results;
        private readonly HashSet<PlanEntry> _createdParents = [];
        private readonly PayloadBuilder _builder;

        public Run(NetBoxClient client, SchemaCatalog catalog, PlanContext context, Dictionary<PlanEntry, ApplyEntry> results)
        {
            _client = client;
            _catalog = catalog;
            _context = context;
            _results = results;
            _builder = new PayloadBuilder(Resolve, ResolveTag);
        }

        private NetBoxClient Client => _client;

        public async Task FirstStepAsync(PlanEntry entry, ApplyEntry applied, CancellationToken cancellationToken)
        {
            ObjectTypeInfo type = Type(entry);
            if (entry.Action == PlanAction.Create)
            {
                JsonObject body = _builder.Build(type, entry.Source, name => !entry.Deferred.Contains(name));
                if (CreatedWithParent(entry) && await FindComponentAsync(type, body, cancellationToken).ConfigureAwait(false) is { } existing)
                {
                    await Client.UpdateAsync(ObjectPath(type, existing), body, cancellationToken).ConfigureAwait(false);
                    applied.TargetId = existing;
                    applied.Outcome = ApplyOutcome.Updated;
                    applied.Adopted = true;
                    applied.Messages.Add("Von NetBox aus der Vorlage angelegt; die Felder wurden übernommen.");
                    return;
                }

                JsonElement created = await Client.CreateAsync(type.Path, body, cancellationToken).ConfigureAwait(false);
                applied.TargetId = created.TryGetProperty("id", out JsonElement id) && id.TryGetInt64(out long value)
                    ? value
                    : throw new NetBoxApiException(201, $"Die Antwort von /{type.Path} enthält keine ID.");
                applied.Outcome = ApplyOutcome.Created;
                if (ComponentParents.Contains(entry.Type))
                {
                    _createdParents.Add(entry);
                }
            }
            else
            {
                HashSet<string> fields = entry.Changes.Select(c => c.Field.Split('.')[0]).ToHashSet(StringComparer.Ordinal);
                HashSet<string> customFields = entry.Changes
                    .Where(c => c.Field.StartsWith("custom_fields.", StringComparison.Ordinal))
                    .Select(c => c.Field["custom_fields.".Length..])
                    .ToHashSet(StringComparer.Ordinal);
                JsonObject body = _builder.Build(type, entry.Source, name => fields.Contains(name) && !entry.Deferred.Contains(name), customFields);
                if (body.Count > 0)
                {
                    await Client.UpdateAsync(ObjectPath(type, entry.TargetId!.Value), body, cancellationToken).ConfigureAwait(false);
                }

                applied.Outcome = ApplyOutcome.Updated;
            }
        }

        public async Task SecondStepAsync(PlanEntry entry, ApplyEntry applied, CancellationToken cancellationToken)
        {
            ObjectTypeInfo type = Type(entry);
            var deferred = entry.Deferred.ToHashSet(StringComparer.Ordinal);
            JsonObject body = _builder.Build(type, entry.Source, deferred.Contains);
            await Client.UpdateAsync(ObjectPath(type, applied.TargetId!.Value), body, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>The component belongs to a device or module that this run created, so NetBox may have created it already.</summary>
        private bool CreatedWithParent(PlanEntry entry) =>
            AutoCreatedComponentTypes.Contains(entry.Type)
            && (Parent(entry, "device") is { } device && _createdParents.Contains(device)
                || Parent(entry, "module") is { } module && _createdParents.Contains(module));

        private PlanEntry? Parent(PlanEntry entry, string field) =>
            entry.Source[field] is JsonObject reference
            && reference[ObjectNormalizer.RefKey] is JsonValue refType && refType.TryGetValue(out string? typeName)
            && ImportSource.SourceId(reference) is { } id
                ? _context.BySource.GetValueOrDefault(new ObjectRef(typeName, id))
                : null;

        /// <summary>The component of the same device with the same name, when the target has exactly one.</summary>
        private async Task<long?> FindComponentAsync(ObjectTypeInfo type, JsonObject body, CancellationToken cancellationToken)
        {
            if (body["device"] is not JsonValue device || !device.TryGetValue(out long deviceId)
                || body["name"] is not JsonValue nameValue || !nameValue.TryGetValue(out string? name)
                || !type.FilterParameters.ContainsKey("device_id") || !type.FilterParameters.ContainsKey("name"))
            {
                return null;
            }

            string query = string.Create(CultureInfo.InvariantCulture,
                $"{type.Path}?device_id={deviceId}&name={Uri.EscapeDataString(name)}&limit=2");
            ListPage page = await Client.GetListPageAsync(query, cancellationToken).ConfigureAwait(false);
            return page.Count == 1 && page.Results[0].TryGetProperty("id", out JsonElement id) && id.TryGetInt64(out long value) ? value : null;
        }

        private long Resolve(JsonObject reference)
        {
            string typeName = reference[ObjectNormalizer.RefKey]!.GetValue<string>();
            if (ImportSource.SourceId(reference) is { } sourceId
                && _context.BySource.TryGetValue(new ObjectRef(typeName, sourceId), out PlanEntry? entry))
            {
                return TargetOf(entry);
            }

            JsonObject? key = ExportKey.OfReference(reference);
            string text = key is null ? "–" : ExportKey.Text(key);
            if (key is null)
            {
                throw new UnresolvedReferenceException($"Verweis auf {typeName} ohne Schlüssel.");
            }

            return Single(typeName, key, text);
        }

        private long ResolveTag(string slug) =>
            _context.Tags.TryGetValue(slug, out PlanEntry? entry)
                ? TargetOf(entry)
                : Single("extras.tag", new JsonObject { ["slug"] = slug }, slug);

        private long Single(string typeName, JsonObject key, string text)
        {
            IReadOnlyList<TargetObject> found = _context.Index.Find(typeName, key);
            return found.Count == 1
                ? found[0].Id
                : throw new UnresolvedReferenceException(found.Count == 0
                    ? $"{typeName} „{text}“ fehlt im Ziel."
                    : $"{typeName} „{text}“ ist im Ziel nicht eindeutig.");
        }

        private long TargetOf(PlanEntry entry)
        {
            ApplyEntry applied = _results[entry];
            return applied.TargetId is { } id && applied.Outcome != ApplyOutcome.NotRun
                ? id
                : throw new UnresolvedReferenceException($"Hängt von {entry.Type} „{entry.Label}“ ab, das nicht importiert werden konnte.");
        }

        private ObjectTypeInfo Type(PlanEntry entry) => _catalog.Find(entry.Type)!;

        private static string ObjectPath(ObjectTypeInfo type, long id) => string.Create(CultureInfo.InvariantCulture, $"{type.Path}{id}/");
    }
}
