namespace AnWa.NetBoxPorter.Core.Keys;

/// <summary>An object of the source instance: type name and ID.</summary>
public readonly record struct ObjectRef(string Type, long Id)
{
    public override string ToString() => $"{Type}#{Id}";
}
