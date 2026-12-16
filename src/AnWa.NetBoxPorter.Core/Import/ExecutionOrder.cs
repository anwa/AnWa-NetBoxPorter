namespace AnWa.NetBoxPorter.Core.Import;

/// <summary>
/// Orders objects so that each comes after the objects it refers to (topological sort). A cycle is broken by deferring
/// one optional reference field on it at a time, preferring <see cref="ImportPlanner.PreferredDeferredFields"/>; a cycle
/// without such a field is an error for its objects.
/// </summary>
internal static class ExecutionOrder
{
    /// <summary><paramref name="From"/> needs <paramref name="To"/> first, because of its field <paramref name="Field"/>.</summary>
    internal sealed record Edge(PlanEntry From, PlanEntry To, string Field, bool Deferrable);

    /// <param name="nodes">The objects in their preferred order (used to decide between independent objects).</param>
    public static List<PlanEntry> Compute(List<PlanEntry> nodes, List<Edge> edges)
    {
        var position = new Dictionary<PlanEntry, int>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < nodes.Count; i++)
        {
            position[nodes[i]] = i;
        }

        List<Edge> active = edges.Where(e => position.ContainsKey(e.From) && position.ContainsKey(e.To)).ToList();
        var removed = new HashSet<PlanEntry>(ReferenceEqualityComparer.Instance);
        while (true)
        {
            int[] component = Components(nodes.Count, active, position);
            var cyclic = new HashSet<int>();
            var sizes = component.GroupBy(c => c).ToDictionary(g => g.Key, g => g.Count());
            foreach (Edge edge in active)
            {
                int c = component[position[edge.From]];
                if (c == component[position[edge.To]] && (sizes[c] > 1 || ReferenceEquals(edge.From, edge.To)))
                {
                    cyclic.Add(c);
                }
            }

            if (cyclic.Count == 0)
            {
                break;
            }

            foreach (int c in cyclic)
            {
                List<Edge> inside = active.Where(e => component[position[e.From]] == c && component[position[e.To]] == c).ToList();
                Edge? candidate = inside.Where(e => e.Deferrable)
                    .OrderBy(e => ImportPlanner.PreferredDeferredFields.Contains(e.Field) ? 0 : 1)
                    .ThenBy(e => e.Field, StringComparer.Ordinal)
                    .ThenBy(e => position[e.From])
                    .FirstOrDefault();
                if (candidate is null)
                {
                    List<PlanEntry> members = nodes.Where(n => component[position[n]] == c).ToList();
                    string fields = string.Join(", ", inside.Select(e => $"{e.From.Type}.{e.Field}").Distinct(StringComparer.Ordinal));
                    foreach (PlanEntry member in members)
                    {
                        member.Fail($"Zyklus ohne optionales Feld, das nachträglich gesetzt werden kann ({fields}).");
                        removed.Add(member);
                    }

                    active.RemoveAll(e => removed.Contains(e.From) || removed.Contains(e.To));
                }
                else
                {
                    if (!candidate.From.Deferred.Contains(candidate.Field))
                    {
                        candidate.From.Deferred.Add(candidate.Field);
                    }

                    active.RemoveAll(e => ReferenceEquals(e.From, candidate.From) && e.Field == candidate.Field);
                }
            }
        }

        // Kahn's algorithm; among the objects that are ready, the one that comes first in the given order.
        var incoming = new int[nodes.Count];
        var outgoing = new List<int>[nodes.Count];
        for (int i = 0; i < nodes.Count; i++)
        {
            outgoing[i] = [];
        }

        foreach (Edge edge in active.DistinctBy(e => (position[e.From], position[e.To])))
        {
            // To before From.
            outgoing[position[edge.To]].Add(position[edge.From]);
            incoming[position[edge.From]]++;
        }

        var ready = new SortedSet<int>();
        for (int i = 0; i < nodes.Count; i++)
        {
            if (incoming[i] == 0 && !removed.Contains(nodes[i]))
            {
                ready.Add(i);
            }
        }

        var order = new List<PlanEntry>();
        while (ready.Count > 0)
        {
            int next = ready.Min;
            ready.Remove(next);
            order.Add(nodes[next]);
            foreach (int dependent in outgoing[next])
            {
                if (--incoming[dependent] == 0 && !removed.Contains(nodes[dependent]))
                {
                    ready.Add(dependent);
                }
            }
        }

        return order;
    }

    /// <summary>Strongly connected components (Tarjan, iterative): the component number of every node.</summary>
    private static int[] Components(int count, List<Edge> edges, Dictionary<PlanEntry, int> position)
    {
        var successors = new List<int>[count];
        for (int i = 0; i < count; i++)
        {
            successors[i] = [];
        }

        foreach (Edge edge in edges)
        {
            successors[position[edge.From]].Add(position[edge.To]);
        }

        var index = new int[count];
        var low = new int[count];
        var onStack = new bool[count];
        var component = new int[count];
        Array.Fill(index, -1);
        var stack = new Stack<int>();
        var work = new Stack<(int Node, int Next)>();
        int counter = 0;
        int components = 0;
        for (int start = 0; start < count; start++)
        {
            if (index[start] >= 0)
            {
                continue;
            }

            work.Push((start, 0));
            while (work.Count > 0)
            {
                (int node, int next) = work.Pop();
                if (next == 0)
                {
                    index[node] = low[node] = counter++;
                    stack.Push(node);
                    onStack[node] = true;
                }

                if (next < successors[node].Count)
                {
                    work.Push((node, next + 1));
                    int successor = successors[node][next];
                    if (index[successor] < 0)
                    {
                        work.Push((successor, 0));
                    }
                    else if (onStack[successor])
                    {
                        low[node] = Math.Min(low[node], index[successor]);
                    }

                    continue;
                }

                if (low[node] == index[node])
                {
                    int member;
                    do
                    {
                        member = stack.Pop();
                        onStack[member] = false;
                        component[member] = components;
                    }
                    while (member != node);
                    components++;
                }

                if (work.Count > 0)
                {
                    int parent = work.Peek().Node;
                    low[parent] = Math.Min(low[parent], low[node]);
                }
            }
        }

        return component;
    }
}
