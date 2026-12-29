using System.Text.Json.Nodes;

using AnWa.NetBoxPorter.Core.Api;
using AnWa.NetBoxPorter.Core.Export;
using AnWa.NetBoxPorter.Core.Keys;
using AnWa.NetBoxPorter.Core.Schema;

namespace AnWa.NetBoxPorter.Core.Import;

/// <summary>
/// Plans an import into a target instance without writing anything: matches every object by natural key, decides
/// create, update, unchanged, skip or error, compares the fields of existing objects, resolves references against the
/// import and the target, and orders the objects so that every object comes after the objects it refers to. Cycles
/// are broken by setting optional reference fields in a second step.
/// </summary>
public sealed class ImportPlanner(NetBoxClient client, SchemaCatalog catalog)
{
    /// <summary>
    /// Fields that are deferred first when a cycle has to be broken: NetBox accepts them only once the referenced
    /// address belongs to the object (a primary IP is an IP of one of the device's interfaces).
    /// </summary>
    public static readonly IReadOnlySet<string> PreferredDeferredFields =
        new HashSet<string>(StringComparer.Ordinal) { "primary_ip4", "primary_ip6", "oob_ip", "primary_mac_address" };

    /// <summary>A reference of an object: the field, the target type, its source ID and key, and the import object it points to.</summary>
    private sealed record Use(string Field, string Type, long? SourceId, JsonObject? Key, string Text, PlanEntry? Internal);

    private sealed record Dependency(PlanEntry From, PlanEntry To, string Field);

    public async Task<ImportPlan> PlanAsync(
        ImportSet input,
        ImportMode mode,
        IProgress<ImportProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var plan = new ImportPlan(mode, catalog.NetBoxVersion);
        var index = new TargetIndex(client, catalog);
        var entries = new List<PlanEntry>();
        var bySource = new Dictionary<ObjectRef, PlanEntry>();
        var tags = new Dictionary<string, PlanEntry>(StringComparer.Ordinal);
        var unknownFields = new SortedSet<string>(StringComparer.Ordinal);

        // The objects and their keys.
        foreach ((string typeName, List<JsonObject> objects) in input.Objects)
        {
            ObjectTypeInfo? type = catalog.Find(typeName) is { } found && found.Name == typeName ? found : null;
            foreach (JsonObject item in objects)
            {
                long id = ImportSource.SourceId(item) ?? throw new ArgumentException($"An object of {typeName} has no $id.", nameof(input));
                JsonObject? key = type is null ? null : ExportKey.Of(type, item);
                var entry = new PlanEntry(typeName, id, key is null ? TargetIndex.Describe(id) : ExportKey.Text(key), item, key);
                entries.Add(entry);
                bySource[new ObjectRef(typeName, id)] = entry;
                if (type is null)
                {
                    entry.Fail(L.F($"The target does not have the type {typeName} (plugin or another NetBox version)."));
                    continue;
                }

                if (key is not null)
                {
                    index.Add(typeName, key);
                }

                if (typeName == "extras.tag" && item["slug"] is JsonValue slug && slug.TryGetValue(out string? tagSlug))
                {
                    tags[tagSlug] = entry;
                }

                foreach ((string name, _) in item)
                {
                    if (name != ObjectNormalizer.IdKey && type.Field(name) is null)
                    {
                        unknownFields.Add($"{typeName}.{name}");
                    }
                }
            }
        }

        if (unknownFields.Count > 0)
        {
            plan.Warnings.Add(L.F($"Fields that the target does not know are ignored: {string.Join(", ", unknownFields)}."));
        }

        // The references of every object; those outside the import are looked up in the target.
        var uses = new Dictionary<PlanEntry, List<Use>>();
        foreach (PlanEntry entry in entries.Where(e => e.Action != PlanAction.Error))
        {
            List<Use> list = References(catalog.Find(entry.Type)!, entry.Source, bySource, tags);
            uses[entry] = list;
            foreach (Use use in list.Where(u => u.Internal is null && u.Key is not null && catalog.Find(u.Type) is not null))
            {
                index.Add(use.Type, use.Key!);
            }
        }

        await index.ResolveAsync(progress, cancellationToken).ConfigureAwait(false);
        progress?.Report(new ImportProgress(ImportPhase.Planning, string.Empty, 0, entries.Count));

        foreach (IGrouping<string, PlanEntry> duplicates in entries
            .Where(e => e.Key is not null && e.Action != PlanAction.Error)
            .GroupBy(e => e.Type + " " + JsonCanon.Of(e.Key))
            .Where(g => g.Count() > 1))
        {
            string ids = string.Join(", ", duplicates.Select(e => e.SourceId));
            foreach (PlanEntry entry in duplicates)
            {
                entry.Fail(L.F($"The key occurs more than once in the import ($id {ids})."));
            }
        }

        // Match every object in the target.
        foreach (PlanEntry entry in entries.Where(e => e.Action != PlanAction.Error))
        {
            Match(entry, mode, index);
        }

        // References that are written: outside the import they must exist in the target.
        var dependencies = new List<Dependency>();
        foreach (PlanEntry entry in entries.Where(e => e.Action is PlanAction.Create or PlanAction.Update))
        {
            HashSet<string> written = entry.Action == PlanAction.Create
                ? entry.Source.Select(p => p.Key).ToHashSet(StringComparer.Ordinal)
                : entry.Changes.Select(c => c.Field.Split('.')[0]).ToHashSet(StringComparer.Ordinal);
            foreach (Use use in uses[entry].Where(u => written.Contains(u.Field)))
            {
                if (use.Internal is { } target)
                {
                    dependencies.Add(new Dependency(entry, target, use.Field));
                }
                else if (use.Key is null)
                {
                    entry.Fail(L.F($"{use.Field}: reference to {use.Type} {use.Text} without a key; it can only be resolved within the export."));
                }
                else if (catalog.Find(use.Type) is null)
                {
                    entry.Fail(L.F($"{use.Field}: the target does not have the type {use.Type}."));
                }
                else
                {
                    int count = index.Find(use.Type, use.Key).Count;
                    if (count == 0)
                    {
                        entry.Fail(L.F($"{use.Field}: {use.Type} “{use.Text}” is missing in the target and in the import."));
                    }
                    else if (count > 1)
                    {
                        entry.Fail(L.F($"{use.Field}: {use.Type} “{use.Text}” is ambiguous in the target ({count} objects)."));
                    }
                }
            }
        }

        // Errors pass on to the objects that depend on them; then the order, which can find unbreakable cycles.
        List<PlanEntry> order;
        do
        {
            Propagate(dependencies, mode);
            order = Order(entries, dependencies);
        }
        while (dependencies.Any(d => d.From.Action is PlanAction.Create or PlanAction.Update && d.To.Action == PlanAction.Error));

        for (int i = 0; i < order.Count; i++)
        {
            order[i].Step = i + 1;
        }

        foreach (PlanEntry entry in order.Where(e => e.Action == PlanAction.Create && ImportApplier.AutoCreatedComponentTypes.Contains(e.Type)))
        {
            if (uses[entry].FirstOrDefault(u => u.Field is "device" or "module" && u.Internal is { Action: PlanAction.Create }) is { } parent)
            {
                entry.Messages.Add(L.F($"If NetBox creates it from the template together with {parent.Type} “{parent.Internal!.Label}”, only its fields are applied."));
            }
        }

        foreach (Dependency dependency in dependencies.Where(d => d.From.Step > 0 && d.To.Step > 0 && !d.From.Deferred.Contains(d.Field)))
        {
            dependency.From.DependsOn.Add(dependency.To);
        }

        foreach (Dependency dependency in dependencies.Where(d => d.From.Step > 0 && d.To.Step > 0 && d.To.Action == PlanAction.Create))
        {
            dependency.From.Requires.Add(dependency.To);
        }

        plan.Context = new PlanContext(index, bySource, tags);

        plan.Entries.AddRange(order);
        plan.Entries.AddRange(entries.Where(e => e.Step == 0)
            .OrderBy(e => e.Type, StringComparer.Ordinal)
            .ThenBy(e => e.SourceId));
        return plan;
    }

    private void Match(PlanEntry entry, ImportMode mode, TargetIndex index)
    {
        if (entry.Key is null)
        {
            if (mode == ImportMode.UpdateOnly)
            {
                entry.Action = PlanAction.Skip;
                entry.Messages.Add(L.T("Without a natural key the object cannot be found in the target."));
            }
            else
            {
                entry.Action = PlanAction.Create;
                entry.Messages.Add(L.T("Without a natural key the object is always created again."));
            }

            return;
        }

        IReadOnlyList<TargetObject> found = index.Find(entry.Type, entry.Key);
        if (found.Count > 1)
        {
            entry.Fail(L.F($"The target has {found.Count} objects with this key (IDs {string.Join(", ", found.Select(f => f.Id))})."));
        }
        else if (found.Count == 1)
        {
            entry.TargetId = found[0].Id;
            if (mode == ImportMode.CreateOnly)
            {
                entry.Action = PlanAction.Skip;
                entry.Messages.Add(L.T("Exists in the target."));
            }
            else
            {
                Diff(catalog.Find(entry.Type)!, entry.Source, found[0].Normalized, entry.Changes);
                entry.Action = entry.Changes.Count == 0 ? PlanAction.Unchanged : PlanAction.Update;
            }
        }
        else if (mode == ImportMode.UpdateOnly)
        {
            entry.Action = PlanAction.Skip;
            entry.Messages.Add(L.T("Does not exist in the target."));
        }
        else
        {
            entry.Action = PlanAction.Create;
        }
    }

    private static void Propagate(List<Dependency> dependencies, ImportMode mode)
    {
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (Dependency dependency in dependencies.Where(d => d.From.Action is PlanAction.Create or PlanAction.Update))
            {
                PlanEntry to = dependency.To;
                if (to.Action == PlanAction.Error)
                {
                    dependency.From.Fail(L.F($"{dependency.Field}: depends on {to.Type} “{to.Label}”, which cannot be imported."));
                    changed = true;
                }
                else if (to.Action == PlanAction.Skip && to.TargetId is null)
                {
                    dependency.From.Fail(L.F($"{dependency.Field}: {to.Type} “{to.Label}” is not created (mode {ModeName(mode)})."));
                    changed = true;
                }
            }
        }
    }

    /// <summary>
    /// The objects to create or update in an order that respects their references. An object also waits for the update
    /// of an object it refers to: a device whose primary IP is moved to one of its interfaces needs that move first.
    /// </summary>
    private List<PlanEntry> Order(List<PlanEntry> entries, List<Dependency> dependencies)
    {
        List<PlanEntry> nodes = entries.Where(e => e.Action is PlanAction.Create or PlanAction.Update).ToList();
        var edges = dependencies
            .Where(d => d.To.Action is PlanAction.Create or PlanAction.Update && d.From.Action is PlanAction.Create or PlanAction.Update
                && !d.From.Deferred.Contains(d.Field))
            .Select(d => new ExecutionOrder.Edge(d.From, d.To, d.Field, Deferrable(d)))
            .ToList();
        return ExecutionOrder.Compute(nodes, edges);
    }

    private bool Deferrable(Dependency dependency)
    {
        if (catalog.Find(dependency.From.Type) is not { } type
            || type.Field(dependency.Field) is not { Required: false } field)
        {
            return false;
        }

        return field.Kind is FieldKind.Reference or FieldKind.GenericReference or FieldKind.ReferenceList or FieldKind.GenericReferenceList or FieldKind.Tags
            && !NaturalKeyTable.For(type).Fields.Contains(dependency.Field);
    }

    private static List<Use> References(ObjectTypeInfo type, JsonObject item, Dictionary<ObjectRef, PlanEntry> bySource, Dictionary<string, PlanEntry> tags)
    {
        var uses = new List<Use>();
        foreach ((string name, JsonNode? value) in item)
        {
            if (name == ObjectNormalizer.IdKey || type.Field(name) is not { } field)
            {
                continue;
            }

            if (field.Kind == FieldKind.Tags && value is JsonArray list)
            {
                foreach (JsonNode? tag in list)
                {
                    if (tag is JsonValue v && v.TryGetValue(out string? slug))
                    {
                        uses.Add(new Use(name, "extras.tag", null, new JsonObject { ["slug"] = slug }, slug, tags.GetValueOrDefault(slug)));
                    }
                }
            }
            else
            {
                Walk(name, value, uses, bySource);
            }
        }

        return uses;
    }

    private static void Walk(string field, JsonNode? node, List<Use> uses, Dictionary<ObjectRef, PlanEntry> bySource)
    {
        switch (node)
        {
            case JsonObject map when map[ObjectNormalizer.RefKey] is JsonValue r && r.TryGetValue(out string? type):
                long? id = ImportSource.SourceId(map);
                JsonObject? key = ExportKey.OfReference(map);
                string text = key is not null ? ExportKey.Text(key) : id is { } n ? TargetIndex.Describe(n) : "–";
                PlanEntry? target = id is { } sourceId ? bySource.GetValueOrDefault(new ObjectRef(type, sourceId)) : null;
                uses.Add(new Use(field, type, id, key, text, target));
                break;

            case JsonObject map:
                foreach ((_, JsonNode? child) in map)
                {
                    Walk(field, child, uses, bySource);
                }

                break;

            case JsonArray array:
                foreach (JsonNode? child in array)
                {
                    Walk(field, child, uses, bySource);
                }

                break;
        }
    }

    /// <summary>The fields of <paramref name="source"/> whose values differ in <paramref name="target"/>.</summary>
    internal static void Diff(ObjectTypeInfo type, JsonObject source, JsonObject target, List<FieldChange> changes)
    {
        foreach ((string name, JsonNode? value) in source)
        {
            if (name == ObjectNormalizer.IdKey || type.Field(name) is not { } field)
            {
                continue;
            }

            JsonNode? old = target[name];
            if (field.Kind == FieldKind.CustomFields && value is JsonObject custom)
            {
                foreach ((string customName, JsonNode? customValue) in custom)
                {
                    JsonNode? oldValue = (old as JsonObject)?[customName];
                    if (!Same(oldValue, customValue))
                    {
                        changes.Add(new FieldChange($"{name}.{customName}", oldValue?.DeepClone(), customValue?.DeepClone()));
                    }
                }
            }
            else if (!Same(old, value))
            {
                changes.Add(new FieldChange(name, old?.DeepClone(), value?.DeepClone()));
            }
        }
    }

    /// <summary>
    /// Whether two field values are equal. Lists are compared without order: NetBox lists of references, tags and
    /// object types are sets, and it returns them in an order of its own.
    /// </summary>
    private static bool Same(JsonNode? a, JsonNode? b)
    {
        JsonNode? left = Comparable(a);
        JsonNode? right = Comparable(b);
        if (left is JsonArray l && right is JsonArray r)
        {
            return l.Select(JsonCanon.Of).Order(StringComparer.Ordinal).SequenceEqual(r.Select(JsonCanon.Of).Order(StringComparer.Ordinal));
        }

        return JsonCanon.Equal(left, right);
    }

    /// <summary>A copy without the source-specific parts of references (<c>$id</c>, <c>$display</c>).</summary>
    private static JsonNode? Comparable(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject map:
                var copy = new JsonObject();
                bool reference = map.ContainsKey(ObjectNormalizer.RefKey);
                foreach ((string name, JsonNode? value) in map)
                {
                    if (!reference || name is not (ObjectNormalizer.IdKey or ObjectNormalizer.DisplayKey))
                    {
                        copy[name] = Comparable(value);
                    }
                }

                return copy;

            case JsonArray array:
                return new JsonArray(array.Select(Comparable).ToArray());

            default:
                return node?.DeepClone();
        }
    }

    public static string ModeName(ImportMode mode) => mode switch
    {
        ImportMode.CreateOnly => "create-only",
        ImportMode.UpdateOnly => "update-only",
        _ => "upsert",
    };
}
