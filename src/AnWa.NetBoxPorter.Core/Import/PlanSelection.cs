namespace AnWa.NetBoxPorter.Core.Import;

/// <summary>
/// Which objects of a plan are written. Only objects that the plan creates or updates can be chosen; at first all of
/// them are. The selection stays consistent: an object that is created by the import can only be written together with
/// the objects it refers to, so selecting an object also selects the new objects it needs, and deselecting a new object
/// also deselects the objects that need it.
/// </summary>
public sealed class PlanSelection
{
    private readonly HashSet<PlanEntry> _selected;
    private readonly Dictionary<PlanEntry, List<PlanEntry>> _requiredBy = [];

    public PlanSelection(ImportPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        Plan = plan;
        _selected = plan.Entries.Where(IsSelectable).ToHashSet();
        foreach (PlanEntry entry in plan.Entries)
        {
            foreach (PlanEntry required in entry.Requires)
            {
                if (!_requiredBy.TryGetValue(required, out List<PlanEntry>? list))
                {
                    list = [];
                    _requiredBy[required] = list;
                }

                list.Add(entry);
            }
        }
    }

    public ImportPlan Plan { get; }

    /// <summary>Number of selected objects.</summary>
    public int Count => _selected.Count;

    /// <summary>Number of objects that can be selected.</summary>
    public int SelectableCount => Plan.Entries.Count(IsSelectable);

    public int CountOf(PlanAction action) => _selected.Count(e => e.Action == action);

    public static bool IsSelectable(PlanEntry entry) => entry is { Action: PlanAction.Create or PlanAction.Update };

    public bool IsSelected(PlanEntry entry) => _selected.Contains(entry);

    /// <summary>
    /// Selects or deselects an object together with the objects that have to follow it. Returns every object whose
    /// state changed, <paramref name="entry"/> first; empty when nothing changed.
    /// </summary>
    public IReadOnlyList<PlanEntry> Set(PlanEntry entry, bool selected)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (!IsSelectable(entry) || IsSelected(entry) == selected)
        {
            return [];
        }

        var changed = new List<PlanEntry>();
        var pending = new Stack<PlanEntry>([entry]);
        while (pending.TryPop(out PlanEntry? current))
        {
            if (!IsSelectable(current) || IsSelected(current) == selected)
            {
                continue;
            }

            if (selected)
            {
                _selected.Add(current);
            }
            else
            {
                _selected.Remove(current);
            }

            changed.Add(current);
            IEnumerable<PlanEntry> next = selected ? current.Requires : _requiredBy.GetValueOrDefault(current) ?? [];
            foreach (PlanEntry other in next)
            {
                pending.Push(other);
            }
        }

        return changed;
    }

    public void SelectAll()
    {
        foreach (PlanEntry entry in Plan.Entries.Where(IsSelectable))
        {
            _selected.Add(entry);
        }
    }

    public void SelectNone() => _selected.Clear();
}
