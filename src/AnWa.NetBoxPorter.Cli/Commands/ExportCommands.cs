using System.CommandLine;

using AnWa.NetBoxPorter.Core;
using AnWa.NetBoxPorter.Core.Api;
using AnWa.NetBoxPorter.Core.Export;
using AnWa.NetBoxPorter.Core.Profiles;
using AnWa.NetBoxPorter.Core.Schema;

using Spectre.Console;

namespace AnWa.NetBoxPorter.Cli.Commands;

/// <summary><c>endpoints</c> lists the exportable object types; <c>export</c> writes them to files.</summary>
internal static class ExportCommands
{
    public static Command Endpoints(CliHost host)
    {
        var profile = SchemaCommands.ProfileOption();
        var refresh = RefreshOption();
        var app = new Option<string?>("--app", "-a") { Description = "Nur die Endpunkte dieses Bereichs, z. B. dcim" };
        var command = new Command("endpoints", "Exportierbare Endpunkte einer NetBox-Instanz anzeigen") { profile, app, refresh };
        command.SetAction((parse, cancellationToken) => CommandRunner.RunAsync(host, parse, async () =>
        {
            ConnectionProfile connection = host.Store.Get(parse.GetValue(profile)!);
            using NetBoxClient client = host.CreateClientFactory(parse.GetValue(host.Verbose)).Create(connection);
            SchemaLoadResult loaded = await host.SchemaCache.LoadAsync(client, parse.GetValue(refresh), cancellationToken).ConfigureAwait(false);
            string? appFilter = parse.GetValue(app);
            List<ObjectTypeInfo> types = loaded.Catalog.Types
                .Where(t => appFilter is null || t.App.Equals(appFilter, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (types.Count == 0)
            {
                return CommandRunner.Fail(host, parse, $"Der Bereich „{appFilter}“ hat keine exportierbaren Endpunkte.", ExitCodes.InvalidUsage);
            }

            if (parse.GetValue(host.Json))
            {
                host.WriteJson(new
                {
                    profile = connection.Name,
                    netboxVersion = loaded.Catalog.NetBoxVersion,
                    schemaFromCache = loaded.FromCache,
                    endpoints = types.Select(t => new
                    {
                        endpoint = t.Endpoint,
                        type = t.Name,
                        app = t.App,
                        path = "/" + t.Path,
                        inAppSelection = t.InAppSelection,
                        references = t.Fields.Where(f => f.TargetType is not null && f.Kind != FieldKind.Tags).Select(f => f.TargetType).Distinct().Order(StringComparer.Ordinal),
                    }),
                });
                return ExitCodes.Ok;
            }

            var table = new Table().Border(TableBorder.Rounded).AddColumn("Bereich").AddColumn("Endpunkt").AddColumn("Typ").AddColumn("Hinweis");
            foreach (ObjectTypeInfo type in types)
            {
                table.AddRow(
                    Markup.Escape(type.App),
                    Markup.Escape(type.Endpoint),
                    Markup.Escape(type.Name),
                    type.InAppSelection ? string.Empty : "[grey]nur einzeln wählbar[/]");
            }

            host.Out.Write(table);
            host.Out.MarkupLineInterpolated($"{types.Count} Endpunkte, NetBox {loaded.Catalog.NetBoxVersion}{(loaded.FromCache ? " (Schema aus dem Cache)" : string.Empty)}");
            return ExitCodes.Ok;
        }));
        return command;
    }

    public static Command Export(CliHost host)
    {
        var profile = SchemaCommands.ProfileOption();
        var refresh = RefreshOption();
        var select = new Option<string[]>("--select", "-s")
        {
            Description = "Bereiche (dcim), Endpunkte (dcim.sites) oder Typen (dcim.site); mehrfach oder mit Komma getrennt",
            Required = true,
            AllowMultipleArgumentsPerToken = true,
        };
        var filter = new Option<string[]>("--filter", "-f")
        {
            Description = "NetBox-Filter name=wert für alle Endpunkte oder endpunkt:name=wert für einen; mehrfach möglich",
        };
        var format = new Option<ExportFormat?>("--format") { Description = "json oder yaml; Vorgabe: Dateiendung von --out, sonst yaml" };
        var output = new Option<string>("--out", "-o")
        {
            Description = "Zieldatei (.json, .yaml, .yml) oder Ordner für eine Datei je Objekttyp",
            Required = true,
        };
        var withDependencies = new Option<bool>("--with-dependencies", "-d")
        {
            Description = "Alle Objekte mitexportieren, auf die die Auswahl verweist (transitiv)",
        };
        var pageSize = new Option<int>("--page-size")
        {
            Description = $"Objekte je Anfrage (1 bis {ExportRequest.MaxPageSize})",
            DefaultValueFactory = _ => ExportRequest.DefaultPageSize,
        };
        pageSize.Validators.Add(result =>
        {
            int value = result.GetValueOrDefault<int>();
            if (value is < 1 or > ExportRequest.MaxPageSize)
            {
                result.AddError($"--page-size muss zwischen 1 und {ExportRequest.MaxPageSize} liegen.");
            }
        });

        var command = new Command("export", "Objekte einer NetBox-Instanz in JSON- oder YAML-Dateien exportieren")
        {
            profile, select, filter, withDependencies, format, output, pageSize, refresh,
        };
        command.SetAction((parse, cancellationToken) => CommandRunner.RunAsync(host, parse, async () =>
        {
            string target = parse.GetValue(output)!;
            ExportFormat? byPath = ExportFileWriter.FormatOfPath(target);
            ExportFormat? requested = parse.GetValue(format);
            if (byPath is not null && requested is not null && byPath != requested)
            {
                return CommandRunner.Fail(host, parse, $"--format {requested.ToString()!.ToLowerInvariant()} passt nicht zur Dateiendung von „{target}“.", ExitCodes.InvalidUsage);
            }

            List<ExportFilter> filters;
            try
            {
                filters = (parse.GetValue(filter) ?? []).Select(ExportFilter.Parse).ToList();
            }
            catch (FormatException ex)
            {
                return CommandRunner.Fail(host, parse, ex.Message, ExitCodes.InvalidUsage);
            }

            ConnectionProfile connection = host.Store.Get(parse.GetValue(profile)!);
            using NetBoxClient client = host.CreateClientFactory(parse.GetValue(host.Verbose)).Create(connection);
            SchemaLoadResult loaded = await host.SchemaCache.LoadAsync(client, parse.GetValue(refresh), cancellationToken).ConfigureAwait(false);

            var request = new ExportRequest(parse.GetValue(select)!, filters, parse.GetValue(pageSize), parse.GetValue(withDependencies));
            var exporter = new Exporter(client, loaded.Catalog);
            IReadOnlyList<ObjectTypeInfo> types = exporter.Resolve(request);
            bool json = parse.GetValue(host.Json);
            IReadOnlyList<string> warnings = Exporter.CheckFilters(types, filters, loaded.Catalog);
            if (!json)
            {
                foreach (string warning in warnings)
                {
                    host.WriteWarning(warning);
                }
            }

            var progress = new SynchronousProgress<ExportProgress>(p =>
            {
                if (!json && parse.GetValue(host.Verbose))
                {
                    string line = p.Phase switch
                    {
                        ExportPhase.Dependencies => $"Abhängigkeiten {p.Type}: {p.Read}",
                        ExportPhase.Keys => $"Schlüssel für {p.Total} referenzierte Objekte",
                        _ => $"{p.TypeIndex}/{p.TypeCount} {p.Type}: {p.Read} von {p.Total}",
                    };
                    host.Error.MarkupLineInterpolated($"[grey]{line}[/]");
                }
            });
            ExportDocument document = await exporter.ExportAsync(request, connection.Name, AppVersion.Current, progress, cancellationToken).ConfigureAwait(false);
            ExportFormat effective = byPath ?? requested ?? ExportFormat.Yaml;
            IReadOnlyList<string> files = ExportFileWriter.Write(document, target, effective);

            if (json)
            {
                host.WriteJson(new
                {
                    profile = connection.Name,
                    netboxVersion = loaded.Catalog.NetBoxVersion,
                    format = effective,
                    objects = document.Objects.ToDictionary(o => o.Key, o => o.Value.Count),
                    dependencies = document.Dependencies,
                    total = document.ObjectCount,
                    files,
                    warnings = warnings.Concat(document.Warnings),
                });
                return ExitCodes.Ok;
            }

            foreach (string warning in document.Warnings)
            {
                host.WriteWarning(warning);
            }

            var table = new Table().Border(TableBorder.Rounded).AddColumn("Typ").AddColumn(new TableColumn("Objekte").RightAligned());
            if (document.Dependencies.Count > 0)
            {
                table.AddColumn(new TableColumn("davon Abhängigkeiten").RightAligned());
            }

            foreach ((string type, List<System.Text.Json.Nodes.JsonObject> objects) in document.Objects.Where(o => o.Value.Count > 0))
            {
                string count = objects.Count.ToString(System.Globalization.CultureInfo.CurrentCulture);
                if (document.Dependencies.Count > 0)
                {
                    int added = document.Dependencies.GetValueOrDefault(type);
                    table.AddRow(Markup.Escape(type), count, added == 0 ? string.Empty : added.ToString(System.Globalization.CultureInfo.CurrentCulture));
                }
                else
                {
                    table.AddRow(Markup.Escape(type), count);
                }
            }

            int empty = document.Objects.Count(o => o.Value.Count == 0);
            if (table.Rows.Count > 0)
            {
                host.Out.Write(table);
            }

            if (empty > 0)
            {
                host.Out.MarkupLineInterpolated($"[grey]{empty} ausgewählte Typen ohne Objekte.[/]");
            }

            host.Out.MarkupLineInterpolated($"{document.ObjectCount} Objekte aus [bold]{connection.Name}[/] exportiert:");
            foreach (string file in files)
            {
                host.Out.WriteLine("  " + file);
            }

            return ExitCodes.Ok;
        }));
        return command;
    }

    private static Option<bool> RefreshOption() => new("--refresh-schema") { Description = "Schema neu vom Server laden statt aus dem Cache" };

    /// <summary>Reports on the calling thread; <see cref="Progress{T}"/> would post to the thread pool.</summary>
    private sealed class SynchronousProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
