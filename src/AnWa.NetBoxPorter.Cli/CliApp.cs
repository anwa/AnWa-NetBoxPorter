using System.CommandLine;

using AnWa.NetBoxPorter.Cli.Commands;
using AnWa.NetBoxPorter.Core;

using Spectre.Console;

namespace AnWa.NetBoxPorter.Cli;

/// <summary>Builds the command tree and runs it.</summary>
internal static class CliApp
{
    public static async Task<int> RunAsync(string[] args, CliHost host)
    {
        var root = new RootCommand($"AnWa NetBoxPorter {AppVersion.Current} – NetBox-Daten exportieren und in eine andere NetBox importieren.")
        {
            host.Verbose,
            host.Json,
            ProfileCommands.Create(host),
            SchemaCommands.Create(host),
            ExportCommands.Endpoints(host),
            ExportCommands.Export(host),
            ImportCommands.Import(host),
        };

        ParseResult parseResult = root.Parse(args);
        if (parseResult.Errors.Count > 0)
        {
            foreach (var error in parseResult.Errors)
            {
                host.WriteError(error.Message);
            }

            host.Error.MarkupLine("Hilfe: [bold]netbox-porter --help[/]");
            return ExitCodes.InvalidUsage;
        }

        try
        {
            return await parseResult.InvokeAsync(new InvocationConfiguration { EnableDefaultExceptionHandler = false }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            host.WriteError("Abgebrochen.");
            return ExitCodes.UnexpectedError;
        }
        catch (Exception ex)
        {
            host.WriteError($"Unerwarteter Fehler: {ex.Message}");
            if (parseResult.GetValue(host.Verbose))
            {
                host.Error.WriteException(ex);
            }

            return ExitCodes.UnexpectedError;
        }
    }
}
