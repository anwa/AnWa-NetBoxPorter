using System.Text.Json.Nodes;

using AnWa.NetBoxPorter.Core.Keys;

namespace AnWa.NetBoxPorter.Core.Import;

/// <summary>How objects that already exist in the target, or do not, are treated.</summary>
public enum ImportMode
{
    /// <summary>Only new objects are created; existing ones are skipped.</summary>
    CreateOnly,

    /// <summary>New objects are created, existing ones updated.</summary>
    Upsert,

    /// <summary>Only existing objects are updated; new ones are skipped.</summary>
    UpdateOnly,
}

public enum PlanAction
{
    Create,
    Update,
    Unchanged,
    Skip,
    Error,
}

public enum ImportPhase
{
    /// <summary>Objects of the target are looked up by natural key, type by type.</summary>
    Lookup,

    /// <summary>The keys of the target objects and of their references are computed.</summary>
    Keys,

    /// <summary>Actions, field changes, dependencies and order are determined.</summary>
    Planning,
}

public sealed record ImportProgress(ImportPhase Phase, string Type, int Done, int Total);

/// <summary>A field of an object to update: the value in the target and the value from the import.</summary>
public sealed record FieldChange(string Field, JsonNode? Old, JsonNode? New);

/// <summary>One object of the import and what the import does with it.</summary>
public sealed class PlanEntry(string type, long sourceId, string label, JsonObject source, JsonObject? key)
{
    public string Type { get; } = type;

    /// <summary>The <c>$id</c> of the object in the export.</summary>
    public long SourceId { get; } = sourceId;

    /// <summary>The natural key as text, for people.</summary>
    public string Label { get; } = label;

    public JsonObject? Key { get; } = key;

    public PlanAction Action { get; internal set; }

    /// <summary>The ID of the matching object in the target, when there is one.</summary>
    public long? TargetId { get; internal set; }

    /// <summary>Position in the execution order (1, 2, …) of objects that are created or updated; 0 otherwise.</summary>
    public int Step { get; internal set; }

    /// <summary>Fields that change, for updates.</summary>
    public List<FieldChange> Changes { get; } = [];

    /// <summary>Fields that are left out when the object is created and set in a second step, to break a cycle.</summary>
    public List<string> Deferred { get; } = [];

    /// <summary>Why the object is skipped or has an error.</summary>
    public List<string> Messages { get; } = [];

    internal JsonObject Source { get; } = source;

    /// <summary>Objects of the import that must be written before this one (its references, without the deferred fields).</summary>
    internal HashSet<PlanEntry> DependsOn { get; } = [];

    /// <summary>Objects of the import that are created and that this object refers to, also in deferred fields: without them it cannot be written.</summary>
    internal HashSet<PlanEntry> Requires { get; } = [];

    internal void Fail(string message)
    {
        Action = PlanAction.Error;
        Messages.Add(message);
    }
}

internal sealed record PlanContext(TargetIndex Index, IReadOnlyDictionary<ObjectRef, PlanEntry> BySource, IReadOnlyDictionary<string, PlanEntry> Tags);

/// <summary>Counts of one object type.</summary>
public sealed record PlanTypeSummary(string Type, int Create, int Update, int Unchanged, int Skip, int Error);

/// <summary>The result of planning an import. Nothing is written to the target.</summary>
public sealed class ImportPlan(ImportMode mode, string targetNetBoxVersion)
{
    public ImportMode Mode { get; } = mode;

    public string TargetNetBoxVersion { get; } = targetNetBoxVersion;

    /// <summary>Objects that are created or updated in execution order, then all others by type and source ID.</summary>
    public List<PlanEntry> Entries { get; } = [];

    public List<string> Warnings { get; } = [];

    /// <summary>What applying the plan needs to resolve references: the target lookups and the import objects.</summary>
    internal PlanContext? Context { get; set; }

    public bool HasErrors => Entries.Any(e => e.Action == PlanAction.Error);

    public int Count(PlanAction action) => Entries.Count(e => e.Action == action);

    /// <summary>Number of objects with fields set in a second step.</summary>
    public int DeferredCount => Entries.Count(e => e.Deferred.Count > 0);

    public IReadOnlyList<PlanTypeSummary> Summary() => Entries
        .GroupBy(e => e.Type, StringComparer.Ordinal)
        .OrderBy(g => g.Key, StringComparer.Ordinal)
        .Select(g => new PlanTypeSummary(
            g.Key,
            g.Count(e => e.Action == PlanAction.Create),
            g.Count(e => e.Action == PlanAction.Update),
            g.Count(e => e.Action == PlanAction.Unchanged),
            g.Count(e => e.Action == PlanAction.Skip),
            g.Count(e => e.Action == PlanAction.Error)))
        .ToList();
}
