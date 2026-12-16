using System.CommandLine;
using System.Globalization;

using AnWa.NetBoxPorter.Core;
using AnWa.NetBoxPorter.Core.Api;
using AnWa.NetBoxPorter.Core.Export;
using AnWa.NetBoxPorter.Core.Import;
using AnWa.NetBoxPorter.Core.Profiles;
using AnWa.NetBoxPorter.Core.Schema;

using Spectre.Console;

namespace AnWa.NetBoxPorter.Cli.Commands;

/// <summary><c>import</c> plans the import of export files into a target instance and, with <c>--apply</c>, carries it out.</summary>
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
        var apply = new Option<bool>("--apply") { Description = "Den Plan im Ziel ausführen; ohne diese Option wird nichts geschrieben" };
        var yes = new Option<bool>("--yes", "-y") { Description = "Mit --apply ohne Rückfrage ausführen" };
        var skipErrors = new Option<bool>("--skip-errors") { Description = "Mit --apply die fehlerfreien Objekte übernehmen, auch wenn der Plan Fehler hat" };
        var batchSize = new Option<int>("--batch-size")
        {
            Description = $"Mit --apply Objekte je Anfrage, 1 bis {ImportApplier.MaxBatchSize}; 1 schreibt jedes Objekt einzeln",
            DefaultValueFactory = _ => ImportApplier.DefaultBatchSize,
        };
        batchSize.Validators.Add(result =>
        {
            int value = result.GetValueOrDefault<int>();
            if (value is < 1 or > ImportApplier.MaxBatchSize)
            {
                result.AddError($"--batch-size muss zwischen 1 und {ImportApplier.MaxBatchSize} liegen.");
            }
        });
        var log = new Option<string?>("--log") { Description = "Mit --apply das Ergebnis jedes Objekts als JSON in diese Datei schreiben" };
        var command = new Command("import", "Import in eine NetBox-Instanz planen und mit --apply ausführen")
        {
            profile, input, mode, details, apply, yes, skipErrors, batchSize, log, refresh,
        };

        command.SetAction((parse, cancellationToken) => CommandRunner.RunAsync(host, parse, async () =>
        {
            ImportMode importMode = parse.GetValue(mode) switch
            {
                "create-only" => ImportMode.CreateOnly,
                "update-only" => ImportMode.UpdateOnly,
                _ => ImportMode.Upsert,
            };
            bool json = parse.GetValue(host.Json);
            bool applying = parse.GetValue(apply);
            if (applying && !parse.GetValue(yes) && (!host.IsInteractive || json))
            {
                host.WriteError("--apply ohne Rückfrage nur mit --yes.");
                return ExitCodes.InvalidUsage;
            }

            string? logFile = parse.GetValue(log);
            if (logFile is not null && (!applying || logFile.Trim().Length == 0 || Directory.Exists(logFile)))
            {
                host.WriteError(applying ? "--log braucht einen Dateinamen." : "--log gibt es nur zusammen mit --apply.");
                return ExitCodes.InvalidUsage;
            }

            ImportSet set = ImportSource.Load(parse.GetValue(input)!);
            ConnectionProfile connection = host.Store.Get(parse.GetValue(profile)!);
            using NetBoxClient client = host.CreateClientFactory(parse.GetValue(host.Verbose)).Create(connection);
            SchemaLoadResult loaded = await host.SchemaCache.LoadAsync(client, parse.GetValue(refresh), cancellationToken).ConfigureAwait(false);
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
            bool skip = parse.GetValue(skipErrors);
            bool willApply = applying && (!plan.HasErrors || skip);

            if (json)
            {
                ImportResult? result = willApply
                    ? await ApplyAsync(host, parse, client, loaded.Catalog, plan, skip, parse.GetValue(batchSize), cancellationToken).ConfigureAwait(false)
                    : null;
                if (result is not null)
                {
                    exitCode = result.HasFailures ? ExitCodes.ApplyFailed : ExitCodes.Ok;
                    if (logFile is not null && !WriteLog(host, logFile, result, connection.Name, set.Files))
                    {
                        exitCode = ExitCodes.InvalidUsage;
                    }
                }

                host.WriteJson(new
                {
                    profile = connection.Name,
                    netboxVersion = plan.TargetNetBoxVersion,
                    mode = ImportPlanner.ModeName(importMode),
                    applied = result is not null,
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
                    result = result is null ? null : new
                    {
                        cancelled = result.Cancelled,
                        abortReason = result.AbortReason,
                        requests = new { total = result.Requests, bulk = result.BulkRequests, fallbacks = result.Fallbacks },
                        counts = new
                        {
                            created = result.Count(ApplyOutcome.Created),
                            updated = result.Count(ApplyOutcome.Updated),
                            unchanged = result.Count(ApplyOutcome.Unchanged),
                            skipped = result.Count(ApplyOutcome.Skipped),
                            failed = result.Count(ApplyOutcome.Failed),
                            notRun = result.Count(ApplyOutcome.NotRun),
                        },
                        entries = result.Entries.Select(e => new
                        {
                            type = e.Plan.Type,
                            sourceId = e.Plan.SourceId,
                            label = e.Plan.Label,
                            outcome = OutcomeName(e.Outcome),
                            targetId = e.TargetId,
                            adopted = e.Adopted,
                            messages = e.Messages,
                        }),
                    },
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

            if (!applying)
            {
                host.Out.MarkupLine("[grey]Nur ein Plan: im Ziel wurde nichts geändert. Mit --apply wird er ausgeführt.[/]");
                return exitCode;
            }

            if (!willApply)
            {
                host.WriteError("Der Plan hat Fehler; nichts geändert. Mit --skip-errors werden die fehlerfreien Objekte übernommen.");
                return exitCode;
            }

            int writes = plan.Count(PlanAction.Create) + plan.Count(PlanAction.Update);
            if (writes == 0)
            {
                host.Out.MarkupLine("Nichts zu tun: im Ziel ist alles auf dem Stand des Imports.");
                return ExitCodes.Ok;
            }

            if (!parse.GetValue(yes) && !host.Out.Confirm(
                $"{plan.Count(PlanAction.Create)} Objekte anlegen und {plan.Count(PlanAction.Update)} ändern in [bold]{Markup.Escape(connection.Name)}[/]?",
                defaultValue: false))
            {
                host.Out.MarkupLine("Nichts geändert.");
                return ExitCodes.Ok;
            }

            ImportResult applied = await ApplyAsync(host, parse, client, loaded.Catalog, plan, skip, parse.GetValue(batchSize), cancellationToken).ConfigureAwait(false);
            WriteResult(host, applied, parse.GetValue(details));
            if (logFile is not null)
            {
                if (!WriteLog(host, logFile, applied, connection.Name, set.Files))
                {
                    return ExitCodes.InvalidUsage;
                }

                host.Out.MarkupLineInterpolated($"[grey]Protokoll: {Path.GetFullPath(logFile)}[/]");
            }

            return applied.HasFailures ? ExitCodes.ApplyFailed : ExitCodes.Ok;
        }));
        return command;
    }

    /// <summary>Writes the result log; an error is reported and makes the command fail with exit code 2.</summary>
    private static bool WriteLog(CliHost host, string file, ImportResult result, string profile, IReadOnlyList<ImportFile> files)
    {
        try
        {
            ResultLog.Write(file, result, profile, AppVersion.Current, files);
            return true;
        }
        catch (ExportFileException ex)
        {
            host.WriteError(ex.Message);
            return false;
        }
    }

    private static async Task<ImportResult> ApplyAsync(CliHost host, ParseResult parse, NetBoxClient client, SchemaCatalog catalog, ImportPlan plan, bool skipErrors,
        int batchSize, CancellationToken cancellationToken)
    {
        bool verbose = !parse.GetValue(host.Json) && parse.GetValue(host.Verbose);
        var progress = new SynchronousProgress<ApplyProgress>(p =>
        {
            if (verbose)
            {
                host.Error.MarkupLineInterpolated($"[grey]Schritt {p.Step}: {p.Done + 1}/{p.Total} {p.Type}[/]");
            }
        });
        return await new ImportApplier(client, catalog).ApplyAsync(plan, skipErrors, progress, cancellationToken, batchSize).ConfigureAwait(false);
    }

    private static void WriteResult(CliHost host, ImportResult result, bool details)
    {
        host.Out.MarkupLine("[bold]Ergebnis[/]");
        var table = new Table().Border(TableBorder.Rounded).AddColumn("Typ");
        foreach (string column in new[] { "Angelegt", "Geändert", "Fehlgeschlagen", "Nicht ausgeführt" })
        {
            table.AddColumn(new TableColumn(column).RightAligned());
        }

        foreach (ApplyTypeSummary row in result.Summary().Where(r => r.Created + r.Updated + r.Failed + r.NotRun > 0))
        {
            table.AddRow(
                Markup.Escape(row.Type),
                Count(row.Created),
                Count(row.Updated),
                row.Failed == 0 ? string.Empty : $"[red]{row.Failed}[/]",
                Count(row.NotRun));
        }

        if (table.Rows.Count > 0)
        {
            host.Out.Write(table);
        }

        List<ApplyEntry> shown = details
            ? result.Entries.Where(e => e.Outcome is ApplyOutcome.Created or ApplyOutcome.Updated or ApplyOutcome.Failed or ApplyOutcome.NotRun).ToList()
            : result.Entries.Where(e => e.Outcome == ApplyOutcome.Failed || e.Outcome == ApplyOutcome.NotRun && e.Plan.Action != PlanAction.Error).ToList();
        foreach (ApplyEntry entry in shown.Take(details ? int.MaxValue : ErrorLimit))
        {
            string color = entry.Outcome switch
            {
                ApplyOutcome.Created => "green",
                ApplyOutcome.Updated => "yellow",
                ApplyOutcome.Failed => "red",
                _ => "grey",
            };
            string target = entry.TargetId is { } id ? $" → ID {id}" : string.Empty;
            host.Out.MarkupLine($"[{color}]{Markup.Escape(PlanText.Outcome(entry.Outcome).PadRight(16))}[/] {Markup.Escape(entry.Plan.Type)} „{Markup.Escape(entry.Plan.Label)}“[grey]{target}[/]");
            foreach (string message in entry.Messages)
            {
                host.Out.MarkupLine($"       {Markup.Escape(message)}");
            }
        }

        if (shown.Count > ErrorLimit && !details)
        {
            host.Out.MarkupLineInterpolated($"[grey]… und {shown.Count - ErrorLimit} weitere; --details zeigt alle.[/]");
        }

        if (result.Cancelled)
        {
            host.WriteWarning("Der Import wurde abgebrochen.");
        }

        if (result.AbortReason is { } reason)
        {
            host.WriteError($"Der Import wurde vorzeitig beendet: {reason}");
        }

        host.Out.MarkupLineInterpolated(
            $"{result.Count(ApplyOutcome.Created)} angelegt, {result.Count(ApplyOutcome.Updated)} geändert, {result.Count(ApplyOutcome.Failed)} fehlgeschlagen, {result.Count(ApplyOutcome.NotRun)} nicht ausgeführt.");
        host.Out.MarkupLineInterpolated($"[grey]{PlanText.Requests(result)}[/]");
    }

    internal static string OutcomeName(ApplyOutcome outcome) => ResultLog.OutcomeName(outcome);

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
