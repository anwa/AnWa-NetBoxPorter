using System.Text.Json;
using System.Text.Json.Nodes;

using AnWa.NetBoxPorter.Core.Export;
using AnWa.NetBoxPorter.Core.Keys;

namespace AnWa.NetBoxPorter.Core.Import;

/// <summary>Texts of a plan for the CLI and the GUI (German, like their user interface).</summary>
public static class PlanText
{
    public static string Action(PlanAction action) => action switch
    {
        PlanAction.Create => "Neu",
        PlanAction.Update => "Ändern",
        PlanAction.Unchanged => "Unverändert",
        PlanAction.Skip => "Übersprungen",
        _ => "Fehler",
    };

    /// <summary>How many write requests an import sent, for example "12 Schreibanfragen, davon 3 Sammelanfragen".</summary>
    public static string Requests(ImportResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        string text = $"{result.Requests} {(result.Requests == 1 ? "Schreibanfrage" : "Schreibanfragen")}";
        if (result.BulkRequests > 0)
        {
            text += $", davon {result.BulkRequests} {(result.BulkRequests == 1 ? "Sammelanfrage" : "Sammelanfragen")}";
        }

        if (result.Fallbacks > 0)
        {
            text += $"; {result.Fallbacks} von NetBox abgelehnte {(result.Fallbacks == 1 ? "Sammelanfrage wurde" : "Sammelanfragen wurden")} einzeln wiederholt";
        }

        return text + ".";
    }

    public static string Outcome(ApplyOutcome outcome) => outcome switch
    {
        ApplyOutcome.Created => "Angelegt",
        ApplyOutcome.Updated => "Geändert",
        ApplyOutcome.Unchanged => "Unverändert",
        ApplyOutcome.Skipped => "Übersprungen",
        ApplyOutcome.Failed => "Fehlgeschlagen",
        _ => "Nicht ausgeführt",
    };

    /// <summary>A field value for people: references by their key, lists in brackets, strings without quotes.</summary>
    public static string Value(JsonNode? node) => node switch
    {
        null => "leer",
        JsonObject map when map[ObjectNormalizer.RefKey] is JsonValue type =>
            $"{type.GetValue<string>()} „{(ExportKey.OfReference(map) is { } key ? ExportKey.Text(key) : map[ObjectNormalizer.IdKey]?.ToJsonString())}“",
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
            parts.Add("in Schritt 2: " + string.Join(", ", entry.Deferred));
        }

        return string.Join("; ", parts);
    }
}
