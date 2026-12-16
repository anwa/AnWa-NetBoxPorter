using System.Text.Json.Nodes;

namespace AnWa.NetBoxPorter.Core.Export;

/// <summary>Format of an export file.</summary>
public enum ExportFormat
{
    Json,
    Yaml,
}

/// <summary>Header of an export document; see <c>docs/file-format.md</c>.</summary>
public sealed record ExportHeader(
    string ToolVersion,
    string SourceProfile,
    string SourceNetBoxVersion,
    DateTimeOffset ExportedAt,
    IReadOnlyList<string> Selection,
    IReadOnlyList<string> Filters,
    bool WithDependencies = false)
{
    public const string FormatName = "anwa-netboxporter";
    public const int CurrentFormatVersion = 1;
    public const string ToolName = "AnWa NetBoxPorter";
}

/// <summary>An export: header and the normalized objects per object type, sorted by type name.</summary>
public sealed class ExportDocument(ExportHeader header)
{
    public ExportHeader Header { get; } = header;

    /// <summary>Objects per type name (<c>dcim.site</c>), each list sorted by source ID.</summary>
    public SortedDictionary<string, List<JsonObject>> Objects { get; } = new(StringComparer.Ordinal);

    public int ObjectCount => Objects.Values.Sum(list => list.Count);

    /// <summary>Objects per type that were added as dependencies of the selection (not written to the file).</summary>
    public SortedDictionary<string, int> Dependencies { get; } = new(StringComparer.Ordinal);

    /// <summary>Notes about the export for the user, such as references whose key could not be read (not written to the file).</summary>
    public List<string> Warnings { get; } = [];

    /// <summary>The objects of one type; adds the list when it is missing.</summary>
    public List<JsonObject> ObjectsOf(string type)
    {
        if (!Objects.TryGetValue(type, out List<JsonObject>? list))
        {
            list = [];
            Objects[type] = list;
        }

        return list;
    }
}

/// <summary>An export file cannot be written or read. The message is meant for the user.</summary>
public sealed class ExportFileException(string message, Exception? innerException = null) : Exception(message, innerException);
