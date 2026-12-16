using System.Text.Json;
using System.Text.Json.Nodes;

namespace AnWa.NetBoxPorter.Core.Keys;

/// <summary>Gives the natural key of a referenced object, and learns which objects are referenced.</summary>
public interface IReferenceKeys
{
    /// <summary>
    /// The key fields of the object as written into a reference, or null when the key is not known (yet). The nested
    /// object of the API response, when there is one, may already contain the key fields.
    /// </summary>
    JsonObject? KeyOf(ObjectRef target, JsonElement? nested);
}
