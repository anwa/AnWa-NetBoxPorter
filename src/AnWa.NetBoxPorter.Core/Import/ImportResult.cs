namespace AnWa.NetBoxPorter.Core.Import;

/// <summary>What the import did with one object.</summary>
public enum ApplyOutcome
{
    Created,
    Updated,
    Unchanged,
    Skipped,
    Failed,

    /// <summary>Not attempted: the plan has an error for it, or the import was cancelled or aborted first.</summary>
    NotRun,
}

/// <summary>Step 1 creates and updates the objects in order, step 2 sets the deferred fields.</summary>
public sealed record ApplyProgress(int Step, string Type, int Done, int Total);

/// <summary>One object of the plan and what happened to it.</summary>
public sealed class ApplyEntry(PlanEntry plan)
{
    public PlanEntry Plan { get; } = plan;

    public ApplyOutcome Outcome { get; internal set; } = ApplyOutcome.NotRun;

    /// <summary>The ID of the object in the target, when there is one.</summary>
    public long? TargetId { get; internal set; } = plan.TargetId;

    /// <summary>The object was created by NetBox from the device or module type and was updated with the imported fields.</summary>
    public bool Adopted { get; internal set; }

    public List<string> Messages { get; } = [];

    internal bool Done { get; set; }

    internal bool SecondStepDone { get; set; }

    /// <summary>The plan would write the object, but it was not selected.</summary>
    public bool NotSelected { get; internal set; }

    internal void Fail(string message)
    {
        Outcome = ApplyOutcome.Failed;
        Messages.Add(message);
    }
}

/// <summary>Counts of one object type.</summary>
public sealed record ApplyTypeSummary(string Type, int Created, int Updated, int Unchanged, int Skipped, int Failed, int NotRun);

/// <summary>The result of applying an import plan.</summary>
public sealed class ImportResult(ImportPlan plan)
{
    public ImportPlan Plan { get; } = plan;

    /// <summary>All objects of the plan in the order of the plan.</summary>
    public List<ApplyEntry> Entries { get; } = [];

    /// <summary>The import was cancelled; objects after that point were not attempted.</summary>
    public bool Cancelled { get; internal set; }

    public DateTimeOffset StartedAt { get; internal set; } = DateTimeOffset.Now;

    public DateTimeOffset FinishedAt { get; internal set; } = DateTimeOffset.Now;

    /// <summary>Objects per request that the import was run with.</summary>
    public int BatchSize { get; internal set; } = 1;

    /// <summary>Write requests sent (POST and PATCH), bulk and single.</summary>
    public int Requests { get; internal set; }

    /// <summary>Write requests with several objects.</summary>
    public int BulkRequests { get; internal set; }

    /// <summary>Bulk requests that NetBox rejected and whose objects were then written one by one.</summary>
    public int Fallbacks { get; internal set; }

    /// <summary>Why the import stopped early (connection lost, token rejected), or null.</summary>
    public string? AbortReason { get; internal set; }

    /// <summary>Some objects failed, or the import did not run to the end.</summary>
    public bool HasFailures => Cancelled || AbortReason is not null || Entries.Any(e => e.Outcome == ApplyOutcome.Failed);

    public int Count(ApplyOutcome outcome) => Entries.Count(e => e.Outcome == outcome);

    public IReadOnlyList<ApplyTypeSummary> Summary() => Entries
        .GroupBy(e => e.Plan.Type, StringComparer.Ordinal)
        .OrderBy(g => g.Key, StringComparer.Ordinal)
        .Select(g => new ApplyTypeSummary(
            g.Key,
            g.Count(e => e.Outcome == ApplyOutcome.Created),
            g.Count(e => e.Outcome == ApplyOutcome.Updated),
            g.Count(e => e.Outcome == ApplyOutcome.Unchanged),
            g.Count(e => e.Outcome == ApplyOutcome.Skipped),
            g.Count(e => e.Outcome == ApplyOutcome.Failed),
            g.Count(e => e.Outcome == ApplyOutcome.NotRun)))
        .ToList();
}
