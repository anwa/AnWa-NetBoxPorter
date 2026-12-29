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
        var root = new RootCommand(L.F($"AnWa NetBoxPorter {AppVersion.Current} – export NetBox data and import it into another NetBox."))
        {
            host.Verbose,
            host.Json,
            LanguageCommand.Option(),
            ProfileCommands.Create(host),
            SchemaCommands.Create(host),
            ExportCommands.Endpoints(host),
            ExportCommands.Export(host),
            ImportCommands.Import(host),
            LanguageCommand.Create(host),
        };

        ParseResult parseResult = root.Parse(args);
        if (parseResult.Errors.Count > 0)
        {
            foreach (var error in parseResult.Errors)
            {
                host.WriteError(error.Message);
            }

            host.Error.MarkupLine(L.T("Help: [bold]netbox-porter --help[/]"));
            return ExitCodes.InvalidUsage;
        }

        try
        {
            return await parseResult.InvokeAsync(new InvocationConfiguration { EnableDefaultExceptionHandler = false }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            host.WriteError(L.T("Cancelled."));
            return ExitCodes.UnexpectedError;
        }
        catch (Exception ex)
        {
            host.WriteError(L.F($"Unexpected error: {ex.Message}"));
            if (parseResult.GetValue(host.Verbose))
            {
                host.Error.WriteException(ex);
            }

            return ExitCodes.UnexpectedError;
        }
    }
}
