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
        var app = new Option<string?>("--app", "-a") { Description = L.T("Only the endpoints of this app, e.g. dcim") };
        var command = new Command("endpoints", L.T("Show the exportable endpoints of a NetBox instance")) { profile, app, refresh };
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
                return CommandRunner.Fail(host, parse, L.F($"The app “{appFilter}” has no exportable endpoints."), ExitCodes.InvalidUsage);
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

            var table = new Table().Border(TableBorder.Rounded).AddColumn(L.T("App")).AddColumn(L.T("Endpoint")).AddColumn(L.T("Type")).AddColumn(L.T("Note"));
            foreach (ObjectTypeInfo type in types)
            {
                table.AddRow(
                    Markup.Escape(type.App),
                    Markup.Escape(type.Endpoint),
                    Markup.Escape(type.Name),
                    type.InAppSelection ? string.Empty : L.T("[grey]only selectable on its own[/]"));
            }

            host.Out.Write(table);
            host.Out.MarkupLineInterpolated(loaded.FromCache
                ? L.I($"{types.Count} endpoints, NetBox {loaded.Catalog.NetBoxVersion} (schema from the cache)")
                : L.I($"{types.Count} endpoints, NetBox {loaded.Catalog.NetBoxVersion}"));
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
            Description = L.T("Apps (dcim), endpoints (dcim.sites) or types (dcim.site); several times or separated by commas"),
            Required = true,
            AllowMultipleArgumentsPerToken = true,
        };
        var filter = new Option<string[]>("--filter", "-f")
        {
            Description = L.T("NetBox filter name=value for all endpoints or endpoint:name=value for one; can be repeated"),
        };
        var format = new Option<ExportFormat?>("--format") { Description = L.T("json or yaml; default: file extension of --out, otherwise yaml") };
        var output = new Option<string>("--out", "-o")
        {
            Description = L.T("Target file (.json, .yaml, .yml) or folder for one file per object type"),
            Required = true,
        };
        var withDependencies = new Option<bool>("--with-dependencies", "-d")
        {
            Description = L.T("Also export all objects that the selection refers to (transitively)"),
        };
        var pageSize = new Option<int>("--page-size")
        {
            Description = L.F($"Objects per request (1 to {ExportRequest.MaxPageSize})"),
            DefaultValueFactory = _ => ExportRequest.DefaultPageSize,
        };
        pageSize.Validators.Add(result =>
        {
            int value = result.GetValueOrDefault<int>();
            if (value is < 1 or > ExportRequest.MaxPageSize)
            {
                result.AddError(L.F($"--page-size must be between 1 and {ExportRequest.MaxPageSize}."));
            }
        });

        var command = new Command("export", L.T("Export objects of a NetBox instance to JSON or YAML files"))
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
                return CommandRunner.Fail(host, parse, L.F($"--format {requested.ToString()!.ToLowerInvariant()} does not match the file extension of “{target}”."), ExitCodes.InvalidUsage);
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
                        ExportPhase.Dependencies => L.F($"Dependencies {p.Type}: {p.Read}"),
                        ExportPhase.Keys => L.F($"Keys for {p.Total} referenced objects"),
                        _ => L.F($"{p.TypeIndex}/{p.TypeCount} {p.Type}: {p.Read} of {p.Total}"),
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

            var table = new Table().Border(TableBorder.Rounded).AddColumn(L.T("Type")).AddColumn(new TableColumn(L.T("Objects")).RightAligned());
            if (document.Dependencies.Count > 0)
            {
                table.AddColumn(new TableColumn(L.T("of these dependencies")).RightAligned());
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
                host.Out.MarkupLineInterpolated(L.I($"[grey]{empty} selected types without objects.[/]"));
            }

            host.Out.MarkupLineInterpolated(L.I($"{document.ObjectCount} objects exported from [bold]{connection.Name}[/]:"));
            foreach (string file in files)
            {
                host.Out.WriteLine("  " + file);
            }

            return ExitCodes.Ok;
        }));
        return command;
    }

    internal static Option<bool> RefreshOption() => new("--refresh-schema") { Description = L.T("Load the schema from the server again instead of the cache") };
}
