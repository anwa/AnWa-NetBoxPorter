using System.Text.Json;
using System.Text.Json.Nodes;

using AnWa.NetBoxPorter.Core.Export;
using AnWa.NetBoxPorter.Core.Keys;

namespace AnWa.NetBoxPorter.Core.Import;

/// <summary>Texts of a plan for the CLI and the GUI in the language of the application.</summary>
public static class PlanText
{
    public static string Action(PlanAction action) => action switch
    {
        PlanAction.Create => L.T("New"),
        PlanAction.Update => L.T("Update"),
        PlanAction.Unchanged => L.T("Unchanged"),
        PlanAction.Skip => L.T("Skipped"),
        _ => L.T("Error"),
    };

    /// <summary>How many write requests an import sent, for example "12 write requests, 3 of them bulk".</summary>
    public static string Requests(ImportResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        string text = result.Requests == 1 ? L.T("1 write request") : L.F($"{result.Requests} write requests");
        if (result.BulkRequests > 0)
        {
            text += result.BulkRequests == 1 ? L.T(", 1 of them bulk") : L.F($", {result.BulkRequests} of them bulk");
        }

        if (result.Fallbacks > 0)
        {
            text += result.Fallbacks == 1
                ? L.T("; 1 bulk request rejected by NetBox was repeated one by one")
                : L.F($"; {result.Fallbacks} bulk requests rejected by NetBox were repeated one by one");
        }

        return text + ".";
    }

    public static string Outcome(ApplyOutcome outcome) => outcome switch
    {
        ApplyOutcome.Created => L.T("Created"),
        ApplyOutcome.Updated => L.T("Updated"),
        ApplyOutcome.Unchanged => L.T("Unchanged"),
        ApplyOutcome.Skipped => L.T("Skipped"),
        ApplyOutcome.Failed => L.T("Failed"),
        _ => L.T("Not carried out"),
    };

    /// <summary>A field value for people: references by their key, lists in brackets, strings without quotes.</summary>
    public static string Value(JsonNode? node) => node switch
    {
        null => L.T("empty"),
        JsonObject map when map[ObjectNormalizer.RefKey] is JsonValue type =>
            $"{type.GetValue<string>()} {L.Quote((ExportKey.OfReference(map) is { } key ? ExportKey.Text(key) : map[ObjectNormalizer.IdKey]?.ToJsonString()) ?? string.Empty)}",
        JsonArray array => "[" + string.Join(", ", array.Select(Value)) + "]",
        JsonValue value when value.GetValueKind() == JsonValueKind.String => value.GetValue<string>() is { Length: 0 } ? "\"\"" : value.GetValue<string>(),
        _ => node.ToJsonString(),
    };

    /// <summary>One line of a field change: <c>status: planned → active</c>.</summary>
    public static string Change(FieldChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        return $"{change.Field}: {Value(change.Old)} → {Value(change.New)}";
    }

    /// <summary>All details of an entry in one text: changes, deferred fields and messages.</summary>
    public static string Details(PlanEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var parts = new List<string>();
        parts.AddRange(entry.Messages);
        parts.AddRange(entry.Changes.Select(Change));
        if (entry.Deferred.Count > 0)
        {
            parts.Add(L.F($"in step 2: {string.Join(", ", entry.Deferred)}"));
        }

        return string.Join("; ", parts);
    }
}
