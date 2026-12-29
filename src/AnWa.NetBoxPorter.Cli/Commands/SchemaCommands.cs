using System.CommandLine;

using AnWa.NetBoxPorter.Core.Api;
using AnWa.NetBoxPorter.Core.Profiles;

using Spectre.Console;

namespace AnWa.NetBoxPorter.Cli.Commands;

/// <summary><c>schema</c>: saves the OpenAPI schema of an instance to a file.</summary>
internal static class SchemaCommands
{
    public static Command Create(CliHost host)
    {
        var profile = ProfileOption();
        var output = new Option<FileInfo>("--out", "-o") { Description = L.T("Target file for the schema (JSON)"), Required = true };
        var command = new Command("schema", L.T("Save the OpenAPI schema of a NetBox instance to a file")) { profile, output };
        command.SetAction((parse, cancellationToken) => CommandRunner.RunAsync(host, parse, async () =>
        {
            ConnectionProfile connection = host.Store.Get(parse.GetValue(profile)!);
            using NetBoxClient client = host.CreateClientFactory(parse.GetValue(host.Verbose)).Create(connection);
            string schema = await client.GetSchemaJsonAsync(cancellationToken).ConfigureAwait(false);
            FileInfo file = parse.GetValue(output)!;
            await File.WriteAllTextAsync(file.FullName, schema, cancellationToken).ConfigureAwait(false);

            if (parse.GetValue(host.Json))
            {
                host.WriteJson(new { profile = connection.Name, file = file.FullName, bytes = schema.Length });
            }
            else
            {
                host.Out.MarkupLineInterpolated(L.I($"Schema of [bold]{connection.Name}[/] saved: {file.FullName} ({schema.Length / 1024} KiB)"));
            }

            return ExitCodes.Ok;
        }));
        return command;
    }

    /// <summary>The <c>--profile</c> option of commands that talk to one NetBox instance.</summary>
    public static Option<string> ProfileOption() => new("--profile", "-p") { Description = L.T("Name of the connection profile"), Required = true };
}
