using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using AnWa.NetBoxPorter.Core.Export;

namespace AnWa.NetBoxPorter.Core.Import;

/// <summary>
/// The result of an import as a JSON file: what was planned and what happened to every object, for a record of the
/// change and to find failed objects later. It contains the profile name and the NetBox version of the target, never its
/// URL or token. Format described in <c>docs/import.md</c>.
/// </summary>
public static class ResultLog
{
    public const string Format = "anwa-netboxporter-result";

    public const int FormatVersion = 1;

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>A file name for a log of an import into <paramref name="profile"/> at <paramref name="time"/>.</summary>
    public static string SuggestedFileName(string profile, DateTimeOffset time)
    {
        string safe = string.Concat((profile ?? string.Empty).Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_'));
        return string.Create(CultureInfo.InvariantCulture, $"netboxporter-import-{safe}-{time:yyyyMMdd-HHmmss}.json");
    }

    /// <summary>The log as a JSON document.</summary>
    public static JsonObject Create(ImportResult result, string profile, string toolVersion, IReadOnlyList<ImportFile> files)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(files);
        ImportPlan plan = result.Plan;
        return new JsonObject
        {
            ["format"] = Format,
            ["formatVersion"] = FormatVersion,
            ["tool"] = new JsonObject { ["name"] = ExportHeader.ToolName, ["version"] = toolVersion },
            ["target"] = new JsonObject { ["profile"] = profile, ["netboxVersion"] = plan.TargetNetBoxVersion },
            ["startedAt"] = Time(result.StartedAt),
            ["finishedAt"] = Time(result.FinishedAt),
            ["mode"] = ImportPlanner.ModeName(plan.Mode),
            ["files"] = new JsonArray(files.Select(f => (JsonNode)new JsonObject
            {
                ["path"] = f.Path,
                ["profile"] = f.Header.SourceProfile,
                ["netboxVersion"] = f.Header.SourceNetBoxVersion,
                ["exportedAt"] = Time(f.Header.ExportedAt),
                ["objects"] = f.ObjectCount,
            }).ToArray()),
            ["batchSize"] = result.BatchSize,
            ["requests"] = new JsonObject { ["total"] = result.Requests, ["bulk"] = result.BulkRequests, ["fallbacks"] = result.Fallbacks },
            ["cancelled"] = result.Cancelled,
            ["abortReason"] = result.AbortReason,
            ["counts"] = new JsonObject
            {
                ["created"] = result.Count(ApplyOutcome.Created),
                ["updated"] = result.Count(ApplyOutcome.Updated),
                ["unchanged"] = result.Count(ApplyOutcome.Unchanged),
                ["skipped"] = result.Count(ApplyOutcome.Skipped),
                ["failed"] = result.Count(ApplyOutcome.Failed),
                ["notRun"] = result.Count(ApplyOutcome.NotRun),
            },
            ["warnings"] = new JsonArray(plan.Warnings.Select(w => (JsonNode)JsonValue.Create(w)).ToArray()),
            ["entries"] = new JsonArray(result.Entries.Select(e => (JsonNode)new JsonObject
            {
                ["step"] = e.Plan.Step == 0 ? null : e.Plan.Step,
                ["type"] = e.Plan.Type,
                ["sourceId"] = e.Plan.SourceId,
                ["label"] = e.Plan.Label,
                ["planned"] = e.Plan.Action.ToString().ToLowerInvariant(),
                ["outcome"] = OutcomeName(e.Outcome),
                ["targetId"] = e.TargetId,
                ["adopted"] = e.Adopted,
                ["notSelected"] = e.NotSelected,
                ["changes"] = new JsonArray(e.Plan.Changes.Select(c => (JsonNode)new JsonObject
                {
                    ["field"] = c.Field,
                    ["old"] = c.Old?.DeepClone(),
                    ["new"] = c.New?.DeepClone(),
                }).ToArray()),
                ["deferred"] = new JsonArray(e.Plan.Deferred.Select(d => (JsonNode)JsonValue.Create(d)).ToArray()),
                ["messages"] = new JsonArray(e.Messages.Select(m => (JsonNode)JsonValue.Create(m)).ToArray()),
            }).ToArray()),
        };
    }

    /// <summary>Writes the log to <paramref name="path"/> (UTF-8, through a temporary file).</summary>
    /// <exception cref="ExportFileException">The file cannot be written.</exception>
    public static void Write(string path, ImportResult result, string profile, string toolVersion, IReadOnlyList<ImportFile> files)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string content = Create(result, profile, toolVersion, files).ToJsonString(Indented) + Environment.NewLine;
        string temporary = path + ".tmp";
        try
        {
            string? directory = Path.GetDirectoryName(Path.GetFullPath(path));
            if (directory is not null)
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(temporary, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            throw new ExportFileException($"Das Protokoll {path} kann nicht geschrieben werden: {ex.Message}", ex);
        }
    }

    public static string OutcomeName(ApplyOutcome outcome) => outcome switch
    {
        ApplyOutcome.NotRun => "notRun",
        _ => outcome.ToString().ToLowerInvariant(),
    };

    private static string Time(DateTimeOffset time) => time.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);
}
