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
/// deferred fields in a second step. Objects of one type that do not depend on each other are written together with
/// one request (bulk); when NetBox rejects such a request, which writes all objects or none, they are written one by
/// one to find the rejected ones. An object whose reference cannot be resolved, or that NetBox rejects, fails; the
/// objects that depend on it fail too, all others are still imported. Nothing is ever deleted.
/// </summary>
public sealed class ImportApplier(NetBoxClient client, SchemaCatalog catalog)
{
    /// <summary>Objects per bulk request unless the caller chooses otherwise.</summary>
    public const int DefaultBatchSize = 50;

    /// <summary>Largest batch size accepted.</summary>
    public const int MaxBatchSize = 1000;

    /// <summary>
    /// Components that NetBox creates from the templates of a device type or module type. When the device or module
    /// is created by the import, such a component already exists and is updated instead of created.
    /// </summary>
    public static readonly IReadOnlySet<string> AutoCreatedComponentTypes = new HashSet<string>(StringComparer.Ordinal)
    {
        "dcim.consoleport", "dcim.consoleserverport", "dcim.powerport", "dcim.poweroutlet", "dcim.interface",
        "dcim.frontport", "dcim.rearport", "dcim.devicebay", "dcim.modulebay", "dcim.inventoryitem",
    };

    private static string SecondStepPrefix => L.T("Second step: ");

    private static readonly HashSet<string> ComponentParents = new(StringComparer.Ordinal) { "dcim.device", "dcim.module" };

    /// <param name="plan">A plan of <see cref="ImportPlanner"/>, made against the same target just before.</param>
    /// <param name="skipErrors">Import the objects without errors when the plan has errors; otherwise such a plan is refused.</param>
    /// <param name="progress">Receives the progress of both steps.</param>
    /// <param name="cancellationToken">Stops before the next request; the result names what was done.</param>
    /// <param name="batchSize">Objects per request, 1 to <see cref="MaxBatchSize"/>; 1 writes every object on its own.</param>
    /// <param name="selection">The objects to write; null for all. Objects that are not selected are skipped.</param>
    public async Task<ImportResult> ApplyAsync(
        ImportPlan plan,
        bool skipErrors = false,
        IProgress<ApplyProgress>? progress = null,
        CancellationToken cancellationToken = default,
        int batchSize = DefaultBatchSize,
        PlanSelection? selection = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentOutOfRangeException.ThrowIfLessThan(batchSize, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(batchSize, MaxBatchSize);
        PlanContext context = plan.Context ?? throw new ArgumentException("The plan was not made by ImportPlanner.", nameof(plan));
        if (plan.HasErrors && !skipErrors)
        {
            throw new InvalidOperationException("The plan has errors.");
        }

        if (selection is not null && selection.Plan != plan)
        {
            throw new ArgumentException("The selection belongs to another plan.", nameof(selection));
        }

        var result = new ImportResult(plan) { BatchSize = batchSize, StartedAt = DateTimeOffset.Now };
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
                default:
                    if (selection is not null && !selection.IsSelected(entry))
                    {
                        applied.Outcome = ApplyOutcome.Skipped;
                        applied.NotSelected = true;
                        applied.Messages.Add(L.T("Not selected."));
                        applied.Done = true;
                    }

                    break;
            }

            results[entry] = applied;
            result.Entries.Add(applied);
        }

        var run = new Run(client, catalog, context, results, result, cancellationToken);
        List<PlanEntry> ordered = plan.Entries.Where(e => e.Step > 0 && !results[e].NotSelected).OrderBy(e => e.Step).ToList();
        List<ApplyEntry> current = [];
        try
        {
            int done = 0;
            foreach (List<PlanEntry> batch in Batches(ordered, batchSize))
            {
                progress?.Report(new ApplyProgress(1, batch[0].Type, done, ordered.Count));
                cancellationToken.ThrowIfCancellationRequested();
                current = batch.Select(e => results[e]).ToList();
                await run.FirstStepAsync(batch).ConfigureAwait(false);
                current.ForEach(a => a.Done = true);
                done += batch.Count;
            }

            current = [];
            List<PlanEntry> second = ordered.Where(e => e.Deferred.Count > 0 && results[e].Outcome is ApplyOutcome.Created or ApplyOutcome.Updated).ToList();
            done = 0;
            foreach (List<PlanEntry> batch in second.GroupBy(e => e.Type, StringComparer.Ordinal).SelectMany(g => g.Chunk(batchSize)).Select(c => c.ToList()))
            {
                progress?.Report(new ApplyProgress(2, batch[0].Type, done, second.Count));
                cancellationToken.ThrowIfCancellationRequested();
                await run.SecondStepAsync(batch).ConfigureAwait(false);
                done += batch.Count;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            result.Cancelled = true;
        }
        catch (NetBoxConnectionException ex)
        {
            result.AbortReason = ex.Message;
            foreach (ApplyEntry applied in current.Where(a => !a.Done))
            {
                applied.Messages.Add(L.T("The connection was lost at this object; whether NetBox has written it is unknown."));
            }
        }
        catch (NetBoxApiException ex) when (ex.StatusCode == 401)
        {
            result.AbortReason = ex.Message;
        }

        if (result.Cancelled || result.AbortReason is not null)
        {
            foreach (ApplyEntry applied in result.Entries.Where(e => !e.Done))
            {
                applied.Outcome = applied.Outcome == ApplyOutcome.Failed ? ApplyOutcome.Failed : ApplyOutcome.NotRun;
                applied.Messages.Add(result.Cancelled ? L.T("Not carried out: the import was cancelled.") : L.T("Not carried out: the import ended early."));
            }

            foreach (ApplyEntry applied in result.Entries.Where(e => e.Done && e.Plan.Deferred.Count > 0 && !e.SecondStepDone
                && e.Outcome is ApplyOutcome.Created or ApplyOutcome.Updated))
            {
                applied.Messages.Add(L.F($"Second step not carried out: {string.Join(", ", applied.Plan.Deferred)} is still missing."));
            }
        }

        result.FinishedAt = DateTimeOffset.Now;
        return result;
    }

    /// <summary>
    /// Consecutive objects of the plan with the same type and action that do not depend on each other, at most
    /// <paramref name="batchSize"/>: they can be written with one request.
    /// </summary>
    internal static IEnumerable<List<PlanEntry>> Batches(IReadOnlyList<PlanEntry> ordered, int batchSize)
    {
        var batch = new List<PlanEntry>();
        var members = new HashSet<PlanEntry>();
        foreach (PlanEntry entry in ordered)
        {
            if (batch.Count > 0 && (batch.Count >= batchSize || entry.Type != batch[0].Type || entry.Action != batch[0].Action
                || entry.DependsOn.Overlaps(members)))
            {
                yield return batch;
                batch = [];
                members.Clear();
            }

            batch.Add(entry);
            members.Add(entry);
        }

        if (batch.Count > 0)
        {
            yield return batch;
        }
    }

    /// <summary>The state of one run: created objects and how references resolve.</summary>
    private sealed class Run
    {
        private readonly NetBoxClient _client;
        private readonly SchemaCatalog _catalog;
        private readonly PlanContext _context;
        private readonly Dictionary<PlanEntry, ApplyEntry> _results;
        private readonly ImportResult _result;
        private readonly CancellationToken _cancellationToken;
        private readonly HashSet<PlanEntry> _createdParents = [];
        private readonly Dictionary<(string Type, long Device), Dictionary<string, List<long>>> _components = [];
        private readonly PayloadBuilder _builder;

        public Run(NetBoxClient client, SchemaCatalog catalog, PlanContext context, Dictionary<PlanEntry, ApplyEntry> results, ImportResult result,
            CancellationToken cancellationToken)
        {
            _client = client;
            _catalog = catalog;
            _context = context;
            _results = results;
            _result = result;
            _cancellationToken = cancellationToken;
            _builder = new PayloadBuilder(Resolve, ResolveTag);
        }

        /// <summary>A request for one object: its plan entry, result and body; <c>Id</c> is the object to change, null to create one.</summary>
        private sealed record Write(PlanEntry Entry, ApplyEntry Applied, JsonObject Body, long? Id);

        public async Task FirstStepAsync(List<PlanEntry> batch)
        {
            ObjectTypeInfo type = Type(batch[0]);
            var creates = new List<Write>();
            var updates = new List<Write>();
            foreach (PlanEntry entry in batch)
            {
                ApplyEntry applied = _results[entry];
                try
                {
                    if (entry.Action == PlanAction.Create)
                    {
                        JsonObject body = _builder.Build(type, entry.Source, name => !entry.Deferred.Contains(name));
                        if (CreatedWithParent(entry) && await FindComponentAsync(type, body).ConfigureAwait(false) is { } existing)
                        {
                            applied.TargetId = existing;
                            applied.Adopted = true;
                            updates.Add(new Write(entry, applied, body, existing));
                        }
                        else
                        {
                            creates.Add(new Write(entry, applied, body, null));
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
                        if (body.Count == 0)
                        {
                            applied.Outcome = ApplyOutcome.Updated;
                        }
                        else
                        {
                            updates.Add(new Write(entry, applied, body, entry.TargetId!.Value));
                        }
                    }
                }
                catch (UnresolvedReferenceException ex)
                {
                    applied.Fail(ex.Message);
                }
                catch (NetBoxApiException ex) when (ex.StatusCode != 401)
                {
                    applied.Fail(ex.Message);
                }
            }

            await WriteAsync(type, creates, string.Empty, FirstStepWritten).ConfigureAwait(false);
            await WriteAsync(type, updates, string.Empty, FirstStepWritten).ConfigureAwait(false);
        }

        private void FirstStepWritten(Write write)
        {
            write.Applied.Outcome = write.Id is null ? ApplyOutcome.Created : ApplyOutcome.Updated;
            write.Applied.Done = true;
            if (write.Applied.Adopted)
            {
                write.Applied.Messages.Add(L.T("Created by NetBox from the template; the fields were applied."));
            }

            if (write.Id is null && ComponentParents.Contains(write.Entry.Type))
            {
                _createdParents.Add(write.Entry);
            }
        }

        public async Task SecondStepAsync(List<PlanEntry> batch)
        {
            ObjectTypeInfo type = Type(batch[0]);
            var updates = new List<Write>();
            foreach (PlanEntry entry in batch)
            {
                ApplyEntry applied = _results[entry];
                try
                {
                    var deferred = entry.Deferred.ToHashSet(StringComparer.Ordinal);
                    updates.Add(new Write(entry, applied, _builder.Build(type, entry.Source, deferred.Contains), applied.TargetId!.Value));
                }
                catch (UnresolvedReferenceException ex)
                {
                    applied.Fail(SecondStepPrefix + ex.Message);
                    applied.SecondStepDone = true;
                }
            }

            await WriteAsync(type, updates, SecondStepPrefix, w => w.Applied.SecondStepDone = true).ConfigureAwait(false);
        }

        /// <summary>
        /// Writes the objects with one request, or one by one when there is only one or NetBox rejects the request.
        /// Sets the IDs of created objects and calls <paramref name="written"/> for every object as soon as it is
        /// written; marks rejected objects as failed.
        /// </summary>
        private async Task WriteAsync(ObjectTypeInfo type, List<Write> writes, string prefix, Action<Write> written)
        {
            if (writes.Count == 0)
            {
                return;
            }

            if (writes.Count > 1)
            {
                var bodies = new JsonArray();
                foreach (Write write in writes)
                {
                    JsonObject body = (JsonObject)write.Body.DeepClone();
                    if (write.Id is { } id)
                    {
                        body["id"] = id;
                    }

                    bodies.Add(body);
                }

                try
                {
                    _result.Requests++;
                    _result.BulkRequests++;
                    JsonElement response = writes[0].Id is null
                        ? await _client.CreateManyAsync(type.Path, bodies, _cancellationToken).ConfigureAwait(false)
                        : await _client.UpdateManyAsync(type.Path, bodies, _cancellationToken).ConfigureAwait(false);
                    if (writes[0].Id is null)
                    {
                        if (response.ValueKind != JsonValueKind.Array || response.GetArrayLength() != writes.Count)
                        {
                            throw new NetBoxApiException(201, L.F($"The answer of /{type.Path} does not match the created objects."));
                        }

                        for (int i = 0; i < writes.Count; i++)
                        {
                            writes[i].Applied.TargetId = IdOf(response[i], type);
                        }
                    }

                    writes.ForEach(written);
                    return;
                }
                catch (NetBoxApiException ex) when (ex.StatusCode != 401)
                {
                    // NetBox writes a bulk request in one transaction: nothing was written. One by one finds the rejected objects.
                    _result.Fallbacks++;
                }
            }

            foreach (Write write in writes)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    _result.Requests++;
                    if (write.Id is { } id)
                    {
                        await _client.UpdateAsync(ObjectPath(type, id), write.Body, _cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        JsonElement created = await _client.CreateAsync(type.Path, write.Body, _cancellationToken).ConfigureAwait(false);
                        write.Applied.TargetId = IdOf(created, type);
                    }

                    written(write);
                }
                catch (NetBoxApiException ex) when (ex.StatusCode != 401)
                {
                    write.Applied.Fail(prefix + ex.Message);
                    write.Applied.Done = true;
                    write.Applied.SecondStepDone = true;
                }
            }
        }

        private static long IdOf(JsonElement created, ObjectTypeInfo type) =>
            created.ValueKind == JsonValueKind.Object && created.TryGetProperty("id", out JsonElement id) && id.TryGetInt64(out long value)
                ? value
                : throw new NetBoxApiException(201, L.F($"The answer of /{type.Path} contains no ID."));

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

        /// <summary>
        /// The component of the same device with the same name, when the target has exactly one. The components of a
        /// device are read once per type.
        /// </summary>
        private async Task<long?> FindComponentAsync(ObjectTypeInfo type, JsonObject body)
        {
            if (body["device"] is not JsonValue device || !device.TryGetValue(out long deviceId)
                || body["name"] is not JsonValue nameValue || !nameValue.TryGetValue(out string? name)
                || !type.FilterParameters.ContainsKey("device_id"))
            {
                return null;
            }

            if (!_components.TryGetValue((type.Name, deviceId), out Dictionary<string, List<long>>? byName))
            {
                byName = new Dictionary<string, List<long>>(StringComparer.Ordinal);
                const int pageSize = 1000;
                for (int offset = 0; ; offset += pageSize)
                {
                    ListPage page = await _client.GetListPageAsync(
                        string.Create(CultureInfo.InvariantCulture, $"{type.Path}?device_id={deviceId}&limit={pageSize}&offset={offset}"),
                        _cancellationToken).ConfigureAwait(false);
                    foreach (JsonElement component in page.Results)
                    {
                        if (component.TryGetProperty("name", out JsonElement n) && n.ValueKind == JsonValueKind.String
                            && component.TryGetProperty("id", out JsonElement id) && id.TryGetInt64(out long value))
                        {
                            (byName.TryGetValue(n.GetString()!, out List<long>? ids) ? ids : byName[n.GetString()!] = []).Add(value);
                        }
                    }

                    if (page.Results.Count < pageSize || offset + pageSize >= page.Count)
                    {
                        break;
                    }
                }

                _components[(type.Name, deviceId)] = byName;
            }

            return byName.TryGetValue(name, out List<long>? found) && found.Count == 1 ? found[0] : null;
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
            if (key is null)
            {
                throw new UnresolvedReferenceException(L.F($"Reference to {typeName} without a key."));
            }

            return Single(typeName, key, ExportKey.Text(key));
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
                    ? L.F($"{typeName} “{text}” is missing in the target.")
                    : L.F($"{typeName} “{text}” is ambiguous in the target."));
        }

        private long TargetOf(PlanEntry entry)
        {
            ApplyEntry applied = _results[entry];
            if (applied.TargetId is { } id && applied.Outcome != ApplyOutcome.NotRun)
            {
                return id;
            }

            throw new UnresolvedReferenceException(applied.NotSelected
                ? L.F($"Depends on {entry.Type} “{entry.Label}”, which is not selected.")
                : L.F($"Depends on {entry.Type} “{entry.Label}”, which could not be imported."));
        }

        private ObjectTypeInfo Type(PlanEntry entry) => _catalog.Find(entry.Type)!;

        private static string ObjectPath(ObjectTypeInfo type, long id) => string.Create(CultureInfo.InvariantCulture, $"{type.Path}{id}/");
    }
}
