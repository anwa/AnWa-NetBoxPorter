using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AnWa.NetBoxPorter.Core.Export;

/// <summary>Writes and reads export documents as JSON or YAML; see <c>docs/file-format.md</c>.</summary>
public static class ExportFileWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>The format given by the file extension, or null for a folder or another extension.</summary>
    public static ExportFormat? FormatOfPath(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".json" => ExportFormat.Json,
        ".yaml" or ".yml" => ExportFormat.Yaml,
        _ => null,
    };

    public static string Extension(ExportFormat format) => format == ExportFormat.Json ? ".json" : ".yaml";

    /// <summary>
    /// Writes the document to one file when <paramref name="target"/> has a .json/.yaml/.yml extension, otherwise to a
    /// folder with one file per object type. Returns the written files.
    /// </summary>
    public static IReadOnlyList<string> Write(ExportDocument document, string target, ExportFormat format)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(target);

        try
        {
            if (FormatOfPath(target) is not null)
            {
                WriteFile(target, Serialize(document.Header, document.Objects, format));
                return [Path.GetFullPath(target)];
            }

            Directory.CreateDirectory(target);
            var files = new List<string>();
            foreach ((string type, List<JsonObject> objects) in document.Objects.Where(o => o.Value.Count > 0))
            {
                string file = Path.Combine(target, type + Extension(format));
                WriteFile(file, Serialize(document.Header, new SortedDictionary<string, List<JsonObject>>(StringComparer.Ordinal) { [type] = objects }, format));
                files.Add(Path.GetFullPath(file));
            }

            return files;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ExportFileException($"Die Exportdatei kann nicht geschrieben werden: {ex.Message}", ex);
        }
    }

    /// <summary>The document as text.</summary>
    public static string Serialize(ExportHeader header, IDictionary<string, List<JsonObject>> objects, ExportFormat format)
    {
        JsonObject root = ToJson(header, objects);
        return format == ExportFormat.Json
            ? root.ToJsonString(JsonOptions) + "\n"
            : YamlConverter.ToYaml(root);
    }

    /// <summary>Reads one file (JSON or YAML by extension; content starting with <c>{</c> is JSON).</summary>
    /// <exception cref="ExportFileException">The file is not an export document of a known format version.</exception>
    public static ExportDocument Read(string file)
    {
        string text;
        try
        {
            text = File.ReadAllText(file, Utf8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ExportFileException($"„{file}“ kann nicht gelesen werden: {ex.Message}", ex);
        }

        return Parse(text, file);
    }

    /// <summary>Parses the text of an export document; <paramref name="source"/> names it in messages.</summary>
    public static ExportDocument Parse(string text, string source)
    {
        JsonNode? root;
        try
        {
            root = text.TrimStart().StartsWith('{') ? JsonNode.Parse(text) : YamlConverter.FromYaml(text);
        }
        catch (Exception ex) when (ex is JsonException or YamlDotNet.Core.YamlException)
        {
            throw new ExportFileException($"„{source}“ ist kein gültiges JSON oder YAML: {ex.Message}", ex);
        }

        if (root is not JsonObject map || map["format"]?.GetValue<string>() != ExportHeader.FormatName)
        {
            throw new ExportFileException($"„{source}“ ist keine Exportdatei von NetBoxPorter.");
        }

        int version = map["formatVersion"] is JsonValue v && v.TryGetValue(out int n) ? n : 0;
        if (version != ExportHeader.CurrentFormatVersion)
        {
            throw new ExportFileException($"„{source}“ hat die Formatversion {version}; unterstützt wird {ExportHeader.CurrentFormatVersion}.");
        }

        var header = new ExportHeader(
            Text(map["tool"]?["version"]),
            Text(map["source"]?["profile"]),
            Text(map["source"]?["netboxVersion"]),
            DateTimeOffset.TryParse(Text(map["exportedAt"]), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out DateTimeOffset at) ? at : default,
            Strings(map["selection"]),
            Strings(map["filters"]),
            map["withDependencies"] is JsonValue d && d.TryGetValue(out bool dependencies) && dependencies);
        var document = new ExportDocument(header);
        if (map["objects"] is JsonObject objects)
        {
            foreach ((string type, JsonNode? list) in objects)
            {
                if (list is not JsonArray array)
                {
                    throw new ExportFileException($"„{source}“: „objects.{type}“ ist keine Liste.");
                }

                document.ObjectsOf(type).AddRange(array.Select(o => o as JsonObject
                    ?? throw new ExportFileException($"„{source}“: „objects.{type}“ enthält einen Eintrag, der kein Objekt ist.")).Select(o => (JsonObject)o.DeepClone()));
            }
        }

        return document;
    }

    private static JsonObject ToJson(ExportHeader header, IDictionary<string, List<JsonObject>> objects)
    {
        var map = new JsonObject();
        foreach ((string type, List<JsonObject> list) in objects.OrderBy(o => o.Key, StringComparer.Ordinal))
        {
            map[type] = new JsonArray(list.Select(o => (JsonNode)o.DeepClone()).ToArray());
        }

        return new JsonObject
        {
            ["format"] = ExportHeader.FormatName,
            ["formatVersion"] = ExportHeader.CurrentFormatVersion,
            ["tool"] = new JsonObject { ["name"] = ExportHeader.ToolName, ["version"] = header.ToolVersion },
            ["source"] = new JsonObject { ["profile"] = header.SourceProfile, ["netboxVersion"] = header.SourceNetBoxVersion },
            ["exportedAt"] = header.ExportedAt.ToString("yyyy-MM-dd'T'HH:mm:sszzz", System.Globalization.CultureInfo.InvariantCulture),
            ["selection"] = new JsonArray(header.Selection.Select(s => (JsonNode)JsonValue.Create(s)).ToArray()),
            ["filters"] = new JsonArray(header.Filters.Select(s => (JsonNode)JsonValue.Create(s)).ToArray()),
            ["withDependencies"] = header.WithDependencies,
            ["objects"] = map,
        };
    }

    private static void WriteFile(string file, string content)
    {
        string? directory = Path.GetDirectoryName(Path.GetFullPath(file));
        if (directory is not null)
        {
            Directory.CreateDirectory(directory);
        }

        string temporary = file + ".tmp";
        File.WriteAllText(temporary, content, Utf8);
        File.Move(temporary, file, overwrite: true);
    }

    private static string Text(JsonNode? node) => node is JsonValue value && value.TryGetValue(out string? text) ? text : string.Empty;

    private static List<string> Strings(JsonNode? node) => node is JsonArray array ? array.Select(Text).ToList() : [];
}
