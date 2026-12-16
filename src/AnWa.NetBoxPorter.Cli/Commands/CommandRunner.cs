using System.CommandLine;

using AnWa.NetBoxPorter.Core.Api;
using AnWa.NetBoxPorter.Core.Export;
using AnWa.NetBoxPorter.Core.Profiles;
using AnWa.NetBoxPorter.Core.Schema;
using AnWa.NetBoxPorter.Core.Security;

namespace AnWa.NetBoxPorter.Cli.Commands;

/// <summary>Runs command actions and maps the expected errors to exit codes and messages.</summary>
internal static class CommandRunner
{
    public static int Run(CliHost host, ParseResult parse, Func<int> action) =>
        RunAsync(host, parse, () => Task.FromResult(action())).GetAwaiter().GetResult();

    /// <summary>Maps the expected errors to exit codes; everything else reaches the handler in <see cref="CliApp"/>.</summary>
    public static async Task<int> RunAsync(CliHost host, ParseResult parse, Func<Task<int>> action)
    {
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (ProfileException ex)
        {
            return Fail(host, parse, ex.Message, ExitCodes.InvalidUsage);
        }
        catch (SecretProtectionException ex)
        {
            return Fail(host, parse, ex.Message, ExitCodes.InvalidUsage);
        }
        catch (NetBoxConnectionException ex)
        {
            return Fail(host, parse, ex.Message, ExitCodes.ConnectionFailed);
        }
        catch (NetBoxApiException ex)
        {
            return Fail(host, parse, ex.Message, ExitCodes.ConnectionFailed);
        }
        catch (NetBoxUnsupportedException ex)
        {
            return Fail(host, parse, ex.Message, ExitCodes.ConnectionFailed);
        }
        catch (SchemaException ex)
        {
            return Fail(host, parse, ex.Message, ExitCodes.InvalidUsage);
        }
        catch (ExportFileException ex)
        {
            return Fail(host, parse, ex.Message, ExitCodes.InvalidUsage);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Fail(host, parse, $"Dateizugriff fehlgeschlagen: {ex.Message}", ExitCodes.InvalidUsage);
        }
    }

    public static int Fail(CliHost host, ParseResult parse, string message, int exitCode)
    {
        if (parse.GetValue(host.Json))
        {
            host.WriteJson(new { error = message, exitCode });
        }
        else
        {
            host.WriteError(message);
        }

        return exitCode;
    }
}
