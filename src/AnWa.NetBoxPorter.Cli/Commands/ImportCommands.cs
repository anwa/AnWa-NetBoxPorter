using System.CommandLine;
using System.Globalization;

using AnWa.NetBoxPorter.Core.Api;
using AnWa.NetBoxPorter.Core.Import;
using AnWa.NetBoxPorter.Core.Profiles;
using AnWa.NetBoxPorter.Core.Schema;

using Spectre.Console;

namespace AnWa.NetBoxPorter.Cli.Commands;

/// <summary><c>import</c> plans the import of export files into a target instance (dry run).</summary>
internal static class ImportCommands
{
    /// <summary>Errors listed without <c>--details</c>.</summary>
    private const int ErrorLimit = 50;

    public static Command Import(CliHost host)
    {
        var profile = SchemaCommands.ProfileOption();
        profile.Description = "Name des Zielprofils";
        var refresh = ExportCommands.RefreshOption();
        var input = new Option<string[]>("--in", "-i")
        {
            Description = "Exportdatei oder Ordner mit Exportdateien; mehrfach möglich",
            Required = true,
            AllowMultipleArgumentsPerToken = true,
        };
        var mode = new Option<string>("--mode", "-m")
        {
            Description = "create-only: nur neue Objekte; upsert: neue anlegen und vorhandene ändern; update-only: nur vorhandene ändern",
            DefaultValueFactory = _ => "upsert",
        };
        mode.AcceptOnlyFromAmong("create-only", "upsert", "update-only");
        var details = new Option<bool>("--details") { Description = "Jedes Objekt mit seinen Änderungen zeigen, nicht nur die Zusammenfassung" };
        var command = new Command("import", "Import in eine NetBox-Instanz planen (Probelauf; es wird nichts geschrieben)")
        {
            profile, input, mode, details, refresh,
        };

        command.SetAction((parse, cancellationToken) => CommandRunner.RunAsync(host, parse, async () =>
        {
            ImportMode importMode = parse.GetValue(mode) switch
            {
                "create-only" => ImportMode.CreateOnly,
                "update-only" => ImportMode.UpdateOnly,
                _ => ImportMode.Upsert,
            };
            ImportSet set = ImportSource.Load(parse.GetValue(input)!);
            ConnectionProfile connection = host.Store.Get(parse.GetValue(profile)!);
            using NetBoxClient client = host.CreateClientFactory(parse.GetValue(host.Verbose)).Create(connection);
            SchemaLoadResult loaded = await host.SchemaCache.LoadAsync(client, parse.GetValue(refresh), cancellationToken).ConfigureAwait(false);
            bool json = parse.GetValue(host.Json);
            var progress = new SynchronousProgress<ImportProgress>(p =>
            {
                if (!json && parse.GetValue(host.Verbose))
                {
                    string line = p.Phase switch
                    {
                        ImportPhase.Lookup => $"{p.Done}/{p.Total} im Ziel gesucht: {p.Type}",
                        ImportPhase.Keys => $"Schlüssel für {p.Total} Objekte im Ziel",
                        _ => $"Plan für {p.Total} Objekte",
                    };
                    host.Error.MarkupLineInterpolated($"[grey]{line}[/]");
                }
            });
            ImportPlan plan = await new ImportPlanner(client, loaded.Catalog).PlanAsync(set, importMode, progress, cancellationToken).ConfigureAwait(false);
            int exitCode = plan.HasErrors ? ExitCodes.PlanHasErrors : ExitCodes.Ok;

            if (json)
            {
                host.WriteJson(new
                {
                    profile = connection.Name,
                    netboxVersion = plan.TargetNetBoxVersion,
                    mode = ImportPlanner.ModeName(importMode),
                    applied = false,
                    files = set.Files.Select(f => new
                    {
                        path = f.Path,
                        profile = f.Header.SourceProfile,
                        netboxVersion = f.Header.SourceNetBoxVersion,
                        exportedAt = f.Header.ExportedAt,
                        objects = f.ObjectCount,
                    }),
                    counts = new
                    {
                        create = plan.Count(PlanAction.Create),
                        update = plan.Count(PlanAction.Update),
                        unchanged = plan.Count(PlanAction.Unchanged),
                        skip = plan.Count(PlanAction.Skip),
                        error = plan.Count(PlanAction.Error),
                        deferred = plan.DeferredCount,
                    },
                    summary = plan.Summary(),
                    warnings = plan.Warnings,
                    entries = plan.Entries.Select(e => new
                    {
                        step = e.Step == 0 ? (int?)null : e.Step,
                        type = e.Type,
                        sourceId = e.SourceId,
                        label = e.Label,
                        action = e.Action.ToString().ToLowerInvariant(),
                        targetId = e.TargetId,
                        changes = e.Changes.Select(c => new { field = c.Field, old = c.Old, @new = c.New }),
                        deferred = e.Deferred,
                        messages = e.Messages,
                    }),
                });
                return exitCode;
            }

            string sources = string.Join(", ", set.Files.Select(f => f.Header.SourceProfile).Distinct(StringComparer.Ordinal));
            host.Out.MarkupLineInterpolated(
                $"Import-Plan für [bold]{connection.Name}[/] (NetBox {plan.TargetNetBoxVersion}), Modus [bold]{ImportPlanner.ModeName(importMode)}[/]");
            host.Out.MarkupLineInterpolated(
                $"[grey]{set.ObjectCount} Objekte aus {set.Files.Count} {(set.Files.Count == 1 ? "Datei" : "Dateien")}, exportiert aus {sources}[/]");
            foreach (string warning in plan.Warnings)
            {
                host.WriteWarning(warning);
            }

            var table = new Table().Border(TableBorder.Rounded).AddColumn("Typ");
            foreach (string column in new[] { "Neu", "Ändern", "Unverändert", "Übersprungen", "Fehler" })
            {
                table.AddColumn(new TableColumn(column).RightAligned());
            }

            foreach (PlanTypeSummary row in plan.Summary())
            {
                table.AddRow(
                    Markup.Escape(row.Type),
                    Count(row.Create),
                    Count(row.Update),
                    Count(row.Unchanged),
                    Count(row.Skip),
                    row.Error == 0 ? string.Empty : $"[red]{row.Error}[/]");
            }

            if (table.Rows.Count > 0)
            {
                host.Out.Write(table);
            }

            if (parse.GetValue(details))
            {
                foreach (PlanEntry entry in plan.Entries.Where(e => e.Action is not PlanAction.Unchanged))
                {
                    WriteEntry(host, entry);
                }
            }
            else
            {
                List<PlanEntry> errors = plan.Entries.Where(e => e.Action == PlanAction.Error).ToList();
                if (errors.Count > 0)
                {
                    host.Out.MarkupLine("[red]Fehler:[/]");
                    foreach (PlanEntry entry in errors.Take(ErrorLimit))
                    {
                        WriteEntry(host, entry);
                    }

                    if (errors.Count > ErrorLimit)
                    {
                        host.Out.MarkupLineInterpolated($"[grey]… und {errors.Count - ErrorLimit} weitere; --details zeigt alle.[/]");
                    }
                }
            }

            host.Out.MarkupLineInterpolated(
                $"{plan.Count(PlanAction.Create)} neu, {plan.Count(PlanAction.Update)} geändert, {plan.Count(PlanAction.Unchanged)} unverändert, {plan.Count(PlanAction.Skip)} übersprungen, {plan.Count(PlanAction.Error)} Fehler.");
            if (plan.DeferredCount > 0)
            {
                host.Out.MarkupLineInterpolated($"{plan.DeferredCount} {(plan.DeferredCount == 1 ? "Objekt bekommt" : "Objekte bekommen")} Verweise in einem zweiten Schritt, um Zyklen aufzulösen.");
            }

            host.Out.MarkupLine("[grey]Nur ein Plan: im Ziel wurde nichts geändert. Das Übernehmen mit --apply folgt in Version 0.5.[/]");
            return exitCode;
        }));
        return command;
    }

    private static string Count(int value) => value == 0 ? string.Empty : value.ToString(CultureInfo.CurrentCulture);

    private static void WriteEntry(CliHost host, PlanEntry entry)
    {
        string step = entry.Step == 0 ? "    " : entry.Step.ToString(CultureInfo.CurrentCulture).PadLeft(4);
        string color = entry.Action switch
        {
            PlanAction.Create => "green",
            PlanAction.Update => "yellow",
            PlanAction.Error => "red",
            _ => "grey",
        };
        string action = PlanText.Action(entry.Action).PadRight(12);
        string line = $"{step} [{color}]{Markup.Escape(action)}[/] {Markup.Escape(entry.Type)} „{Markup.Escape(entry.Label)}“ [grey]($id {entry.SourceId})[/]";
        host.Out.MarkupLine(line);
        foreach (string message in entry.Messages)
        {
            host.Out.MarkupLine($"       {Markup.Escape(message)}");
        }

        foreach (FieldChange change in entry.Changes)
        {
            host.Out.MarkupLine($"       {Markup.Escape(PlanText.Change(change))}");
        }

        if (entry.Deferred.Count > 0)
        {
            host.Out.MarkupLine($"       [grey]in Schritt 2: {Markup.Escape(string.Join(", ", entry.Deferred))}[/]");
        }
    }
}
