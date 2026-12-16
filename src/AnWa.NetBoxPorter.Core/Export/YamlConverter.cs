using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace AnWa.NetBoxPorter.Core.Export;

/// <summary>
/// Converts between the JSON tree of an export document and YAML. Strings that YAML would read as another type
/// (<c>yes</c>, <c>1.0</c>, <c>null</c>, …) are quoted, so that a document reads back exactly as it was written.
/// </summary>
internal static partial class YamlConverter
{
    public static string ToYaml(JsonNode? root)
    {
        var stream = new YamlStream(new YamlDocument(ToYamlNode(root)));
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        stream.Save(writer, assignAnchors: false);
        string text = writer.ToString();

        // YamlStream ends a document with "...": not needed for a single document.
        return text.EndsWith("...\r\n", StringComparison.Ordinal) ? text[..^5]
            : text.EndsWith("...\n", StringComparison.Ordinal) ? text[..^4]
            : text;
    }

    public static JsonNode? FromYaml(string text)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(text));
        return stream.Documents.Count == 0 ? null : ToJsonNode(stream.Documents[0].RootNode);
    }

    private static YamlNode ToYamlNode(JsonNode? node)
    {
        switch (node)
        {
            case null:
                return new YamlScalarNode("null") { Style = ScalarStyle.Plain };

            case JsonObject map:
                var mapping = new YamlMappingNode();
                foreach ((string key, JsonNode? value) in map)
                {
                    mapping.Add(String(key), ToYamlNode(value));
                }

                return mapping;

            case JsonArray array:
                var sequence = new YamlSequenceNode();
                foreach (JsonNode? item in array)
                {
                    sequence.Add(ToYamlNode(item));
                }

                return sequence;

            default:
                return node.GetValueKind() switch
                {
                    JsonValueKind.String => String(node.GetValue<string>()),
                    JsonValueKind.True => new YamlScalarNode("true") { Style = ScalarStyle.Plain },
                    JsonValueKind.False => new YamlScalarNode("false") { Style = ScalarStyle.Plain },
                    JsonValueKind.Number => new YamlScalarNode(node.ToJsonString()) { Style = ScalarStyle.Plain },
                    _ => new YamlScalarNode("null") { Style = ScalarStyle.Plain },
                };
        }
    }

    private static YamlScalarNode String(string value) =>
        new(value) { Style = IsPlainSafe(value) ? ScalarStyle.Plain : ScalarStyle.DoubleQuoted };

    /// <summary>A string can be written without quotes when a YAML reader would read it back as the same string.</summary>
    internal static bool IsPlainSafe(string value) =>
        value.Length > 0
        && !char.IsWhiteSpace(value[0]) && !char.IsWhiteSpace(value[^1])
        && "-?:,[]{}#&*!|>'\"%@`".IndexOf(value[0], StringComparison.Ordinal) < 0
        && !value.Contains(": ", StringComparison.Ordinal) && !value.Contains(" #", StringComparison.Ordinal)
        && !value.EndsWith(':')
        && !value.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029' or '\ufeff')
        && Infer(value) is JsonValueKind.String
        && !Yaml11Pattern().IsMatch(value);

    private static JsonNode? ToJsonNode(YamlNode node)
    {
        switch (node)
        {
            case YamlMappingNode mapping:
                var map = new JsonObject();
                foreach ((YamlNode key, YamlNode value) in mapping.Children)
                {
                    map[((YamlScalarNode)key).Value ?? string.Empty] = ToJsonNode(value);
                }

                return map;

            case YamlSequenceNode sequence:
                return new JsonArray(sequence.Children.Select(ToJsonNode).ToArray());

            case YamlScalarNode scalar:
                string text = scalar.Value ?? string.Empty;
                if (scalar.Style is not (ScalarStyle.Plain or ScalarStyle.Any))
                {
                    return JsonValue.Create(text);
                }

                return Infer(text) switch
                {
                    JsonValueKind.Null => null,
                    JsonValueKind.True => JsonValue.Create(true),
                    JsonValueKind.False => JsonValue.Create(false),
                    JsonValueKind.Number => JsonNode.Parse(NormalizeNumber(text)),
                    _ => JsonValue.Create(text),
                };

            default:
                throw new ExportFileException($"Nicht unterstützter YAML-Knoten in Zeile {node.Start.Line}.");
        }
    }

    /// <summary>Type of a plain scalar under the YAML 1.2 core schema.</summary>
    private static JsonValueKind Infer(string text) => text switch
    {
        "" or "~" or "null" or "Null" or "NULL" => JsonValueKind.Null,
        "true" or "True" or "TRUE" => JsonValueKind.True,
        "false" or "False" or "FALSE" => JsonValueKind.False,
        _ when NumberPattern().IsMatch(text) || SpecialNumberPattern().IsMatch(text) => JsonValueKind.Number,
        _ => JsonValueKind.String,
    };

    private static string NormalizeNumber(string text) =>
        SpecialNumberPattern().IsMatch(text)
            ? throw new ExportFileException($"Der YAML-Wert „{text}“ ist keine in JSON darstellbare Zahl.")
            : text.StartsWith('+') ? text[1..] : text;

    /// <summary>
    /// Strings that YAML 1.1 readers (PyYAML, older tools) read as booleans, timestamps or sexagesimal numbers; quoted so
    /// that every reader sees a string.
    /// </summary>
    [GeneratedRegex(@"^(y|Y|yes|Yes|YES|n|N|no|No|NO|on|On|ON|off|Off|OFF|[0-9]{4}-[0-9]{1,2}-[0-9]{1,2}([Tt ].*)?|[-+]?[0-9][0-9_]*(:[0-5]?[0-9])+(\.[0-9_]*)?|[-+]?[0-9][0-9_,.]*)$", RegexOptions.CultureInvariant)]
    private static partial Regex Yaml11Pattern();

    [GeneratedRegex(@"^[-+]?(\.[0-9]+|[0-9]+(\.[0-9]*)?)([eE][-+]?[0-9]+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex NumberPattern();

    [GeneratedRegex(@"^([-+]?\.(inf|Inf|INF)|\.(nan|NaN|NAN)|0o[0-7]+|0x[0-9a-fA-F]+)$", RegexOptions.CultureInvariant)]
    private static partial Regex SpecialNumberPattern();
}
