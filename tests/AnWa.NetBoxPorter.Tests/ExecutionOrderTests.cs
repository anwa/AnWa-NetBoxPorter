using System.Text.Json.Nodes;

using AnWa.NetBoxPorter.Core.Import;

namespace AnWa.NetBoxPorter.Tests;

public sealed class ExecutionOrderTests
{
    private static PlanEntry Node(string type, long id) => new(type, id, type + id, new JsonObject(), null) { Action = PlanAction.Create };

    private static ExecutionOrder.Edge Needs(PlanEntry from, PlanEntry to, string field, bool deferrable = false) => new(from, to, field, deferrable);

    [Fact]
    public void ReferencedObjectsComeFirst()
    {
        PlanEntry site = Node("dcim.site", 1), region = Node("dcim.region", 2), parent = Node("dcim.region", 3);

        List<PlanEntry> order = ExecutionOrder.Compute([site, region, parent], [Needs(site, region, "region"), Needs(region, parent, "parent")]);

        Assert.Equal([parent, region, site], order);
    }

    [Fact]
    public void IndependentObjectsKeepTheirOrder()
    {
        PlanEntry a = Node("x.a", 1), b = Node("x.b", 2), c = Node("x.c", 3);

        Assert.Equal([a, b, c], ExecutionOrder.Compute([a, b, c], []));
    }

    [Fact]
    public void BreaksTheDeviceAddressCycleAtThePrimaryAddress()
    {
        PlanEntry device = Node("dcim.device", 1), iface = Node("dcim.interface", 2), address = Node("ipam.ipaddress", 3);
        List<ExecutionOrder.Edge> edges =
        [
            Needs(device, address, "primary_ip4", deferrable: true),
            Needs(address, iface, "assigned_object", deferrable: true),
            Needs(iface, device, "device"),
        ];

        List<PlanEntry> order = ExecutionOrder.Compute([device, iface, address], edges);

        Assert.Equal([device, iface, address], order);
        Assert.Equal(["primary_ip4"], device.Deferred);
        Assert.Empty(address.Deferred);
    }

    [Fact]
    public void DefersAnOptionalFieldWhenNoPreferredFieldIsOnTheCycle()
    {
        PlanEntry a = Node("dcim.region", 1), b = Node("dcim.region", 2);

        List<PlanEntry> order = ExecutionOrder.Compute([a, b], [Needs(a, b, "parent", deferrable: true), Needs(b, a, "parent", deferrable: true)]);

        Assert.Equal(2, order.Count);
        Assert.Equal(1, new[] { a, b }.Count(n => n.Deferred.Count == 1));
    }

    [Fact]
    public void ACycleWithoutOptionalFieldIsAnError()
    {
        PlanEntry a = Node("x.a", 1), b = Node("x.b", 2), free = Node("x.c", 3);

        List<PlanEntry> order = ExecutionOrder.Compute([a, b, free], [Needs(a, b, "b"), Needs(b, a, "a")]);

        Assert.Equal([free], order);
        Assert.Equal(PlanAction.Error, a.Action);
        Assert.Equal(PlanAction.Error, b.Action);
        Assert.Contains("Zyklus", a.Messages[0], StringComparison.Ordinal);
    }

    [Fact]
    public void ASelfReferenceIsDeferred()
    {
        PlanEntry a = Node("x.a", 1);

        Assert.Equal([a], ExecutionOrder.Compute([a], [Needs(a, a, "parent", deferrable: true)]));
        Assert.Equal(["parent"], a.Deferred);
    }

    [Fact]
    public void HandlesLongChains()
    {
        List<PlanEntry> nodes = Enumerable.Range(1, 5000).Select(i => Node("x.a", i)).ToList();
        List<ExecutionOrder.Edge> edges = nodes.Skip(1).Select((n, i) => Needs(nodes[i], n, "next")).ToList();

        List<PlanEntry> order = ExecutionOrder.Compute(nodes, edges);

        Assert.Equal(nodes.AsEnumerable().Reverse(), order);
    }
}
