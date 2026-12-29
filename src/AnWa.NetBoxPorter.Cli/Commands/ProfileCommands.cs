using System.CommandLine;

using AnWa.NetBoxPorter.Core.Api;
using AnWa.NetBoxPorter.Core.Profiles;
using AnWa.NetBoxPorter.Core.Security;

using Spectre.Console;

namespace AnWa.NetBoxPorter.Cli.Commands;

/// <summary><c>profile list|add|edit|remove|test</c>: manage and test NetBox connection profiles.</summary>
internal static class ProfileCommands
{
    public static Command Create(CliHost host) => new("profile", L.T("Manage and test NetBox connection profiles"))
    {
        List(host),
        Add(host),
        Edit(host),
        Remove(host),
        Test(host),
    };

    private static Command List(CliHost host)
    {
        var command = new Command("list", L.T("Show all profiles"));
        command.SetAction(parse => CommandRunner.Run(host, parse, () =>
        {
            IReadOnlyList<ConnectionProfile> profiles = host.Store.Load();
            if (parse.GetValue(host.Json))
            {
                host.WriteJson(profiles.Select(ToJson));
                return ExitCodes.Ok;
            }

            if (profiles.Count == 0)
            {
                host.Out.MarkupLine(L.T("There are no profiles. Create one with [bold]netbox-porter profile add[/]."));
                return ExitCodes.Ok;
            }

            var table = new Table().AddColumns("Name", "URL", "Token", "TLS", "Timeout");
            foreach (ConnectionProfile profile in profiles)
            {
                table.AddRow(
                    Markup.Escape(profile.Name),
                    Markup.Escape(profile.BaseUrl.ToString()),
                    profile.TokenScheme == TokenScheme.V2 ? "v2 (Bearer)" : L.T("legacy (Token)"),
                    Markup.Escape(TlsText(profile)),
                    $"{profile.Timeout.TotalSeconds:0} s");
            }

            host.Out.Write(table);
            return ExitCodes.Ok;
        }));
        return command;
    }

    private static Command Add(CliHost host)
    {
        var name = new Option<string>("--name", "-n") { Description = L.T("Unique profile name"), Required = true };
        var url = new Option<string>("--url") { Description = L.T("Base URL of NetBox, e.g. https://netbox.example.com"), Required = true };
        var token = TokenOption();
        var tokenStdin = TokenStdinOption();
        var skipTls = new Option<bool>("--skip-tls-verify") { Description = L.T("Do not verify the TLS certificate (test systems only)") };
        var caCert = CaCertOption();
        var timeout = TimeoutOption();

        var command = new Command("add", L.T("Create a new profile")) { name, url, token, tokenStdin, skipTls, caCert, timeout };
        command.SetAction(parse => CommandRunner.Run(host, parse, () =>
        {
            string? secret = ReadToken(host, parse, token, tokenStdin, required: true);
            var draft = new ProfileDraft(
                parse.GetValue(name)!,
                parse.GetValue(url)!,
                parse.GetValue(skipTls),
                parse.GetValue(caCert),
                parse.GetValue(timeout));
            ConnectionProfile profile = host.Store.Add(draft, secret!);
            return Saved(host, parse, profile, created: true);
        }));
        return command;
    }

    private static Command Edit(CliHost host)
    {
        var name = NameArgument();
        var newName = new Option<string?>("--new-name") { Description = L.T("New profile name") };
        var url = new Option<string?>("--url") { Description = L.T("New base URL") };
        var token = TokenOption();
        var tokenStdin = TokenStdinOption();
        var skipTls = new Option<bool?>("--skip-tls-verify") { Description = L.T("Do not verify the TLS certificate: true or false") };
        var caCert = CaCertOption(L.T("Path of the CA certificate; an empty text removes it"));
        var timeout = TimeoutOption(L.T("Timeout in seconds; 0 restores the default"));

        var command = new Command("edit", L.T("Change a profile; values that are not given stay as they are"))
        {
            name, newName, url, token, tokenStdin, skipTls, caCert, timeout,
        };
        command.SetAction(parse => CommandRunner.Run(host, parse, () =>
        {
            ConnectionProfile current = host.Store.Get(parse.GetValue(name)!);
            string? secret = ReadToken(host, parse, token, tokenStdin, required: false);
            int? timeoutValue = parse.GetResult(timeout) is null ? current.TimeoutSeconds : parse.GetValue(timeout) is 0 ? null : parse.GetValue(timeout);
            var draft = new ProfileDraft(
                parse.GetValue(newName) ?? current.Name,
                parse.GetValue(url) ?? current.BaseUrl.ToString(),
                parse.GetValue(skipTls) ?? current.SkipCertificateValidation,
                parse.GetResult(caCert) is null ? current.CaCertificatePath : parse.GetValue(caCert),
                timeoutValue);
            ConnectionProfile profile = host.Store.Update(current.Name, draft, secret);
            return Saved(host, parse, profile, created: false);
        }));
        return command;
    }

    private static Command Remove(CliHost host)
    {
        var name = NameArgument();
        var yes = new Option<bool>("--yes", "-y") { Description = L.T("Remove without asking") };
        var command = new Command("remove", L.T("Remove profile")) { name, yes };
        command.SetAction(parse => CommandRunner.Run(host, parse, () =>
        {
            ConnectionProfile profile = host.Store.Get(parse.GetValue(name)!);
            if (!parse.GetValue(yes))
            {
                if (!host.IsInteractive || parse.GetValue(host.Json))
                {
                    host.WriteError(L.T("Without a question only with --yes."));
                    return ExitCodes.InvalidUsage;
                }

                if (!host.Out.Confirm(L.F($"Remove the profile “{Markup.Escape(profile.Name)}”?"), defaultValue: false))
                {
                    host.Out.MarkupLine(L.T("Nothing changed."));
                    return ExitCodes.Ok;
                }
            }

            host.Store.Remove(profile.Name);
            if (parse.GetValue(host.Json))
            {
                host.WriteJson(new { removed = profile.Name });
            }
            else
            {
                host.Out.MarkupLineInterpolated(L.I($"Profile [bold]{profile.Name}[/] removed."));
            }

            return ExitCodes.Ok;
        }));
        return command;
    }

    private static Command Test(CliHost host)
    {
        var name = NameArgument();
        var command = new Command("test", L.T("Check connection, NetBox version, plugins and user of the token")) { name };
        command.SetAction((parse, cancellationToken) => CommandRunner.RunAsync(host, parse, async () =>
        {
            ConnectionProfile profile = host.Store.Get(parse.GetValue(name)!);
            var tester = new ConnectionTester(host.CreateClientFactory(parse.GetValue(host.Verbose)));
            ConnectionTestResult result = await tester.TestAsync(profile, cancellationToken).ConfigureAwait(false);
            int exitCode = result.IsOk ? ExitCodes.Ok : ExitCodes.ConnectionFailed;

            if (parse.GetValue(host.Json))
            {
                host.WriteJson(new
                {
                    profile = profile.Name,
                    url = profile.BaseUrl.ToString(),
                    outcome = result.Outcome,
                    netboxVersion = result.Status?.NetBoxVersion,
                    netboxFullVersion = result.Status?.FullVersion,
                    pythonVersion = result.Status?.PythonVersion,
                    plugins = result.Status?.Plugins,
                    user = result.User?.Username,
                    groups = result.User?.Groups,
                    permissions = result.User?.Permissions,
                    warnings = result.Warnings,
                    error = result.Error,
                    exitCode,
                });
                return exitCode;
            }

            WriteTestResult(host, result);
            return exitCode;
        }));
        return command;
    }

    private static void WriteTestResult(CliHost host, ConnectionTestResult result)
    {
        var grid = new Grid().AddColumn(new GridColumn().NoWrap()).AddColumn();
        grid.AddRow(L.T("Profile"), Markup.Escape(result.Profile.Name));
        grid.AddRow("URL", Markup.Escape(result.Profile.BaseUrl.ToString()));
        grid.AddRow("Token", result.Profile.TokenScheme == TokenScheme.V2 ? "v2 (Bearer)" : L.T("legacy (Token)"));
        if (result.Status is { } status)
        {
            grid.AddRow("NetBox", Markup.Escape(status.FullVersion ?? status.NetBoxVersion));
            grid.AddRow("Python / Django", Markup.Escape($"{status.PythonVersion ?? "?"} / {status.DjangoVersion ?? "?"}"));
            grid.AddRow("Plugins", status.Plugins.Count == 0
                ? L.T("none")
                : Markup.Escape(string.Join(", ", status.Plugins.Select(p => p.Value is null ? p.Key : $"{p.Key} {p.Value}"))));
        }

        if (result.User is { } user)
        {
            grid.AddRow(L.T("User"), Markup.Escape(user.Username));
            grid.AddRow(L.T("Groups"), user.Groups.Count == 0 ? L.T("none") : Markup.Escape(string.Join(", ", user.Groups)));
            grid.AddRow(L.T("Permissions"), user.Permissions.Count == 0 ? L.T("none assigned directly") : Markup.Escape(string.Join(", ", user.Permissions)));
        }

        host.Out.Write(grid);
        foreach (string warning in result.Warnings)
        {
            host.WriteWarning(warning);
        }

        if (result.IsOk)
        {
            host.Out.MarkupLine(L.T("[green]OK[/] – connection and token work."));
        }
        else
        {
            host.WriteError(result.Error ?? result.Outcome.ToString());
        }
    }

    private static int Saved(CliHost host, ParseResult parse, ConnectionProfile profile, bool created)
    {
        IReadOnlyList<string> warnings = ProfileValidation.Warnings(profile);
        if (parse.GetValue(host.Json))
        {
            host.WriteJson(new { profile = ToJson(profile), warnings });
            return ExitCodes.Ok;
        }

        foreach (string warning in warnings)
        {
            host.WriteWarning(warning);
        }

        host.Out.MarkupLineInterpolated(created
            ? L.I($"Profile [bold]{profile.Name}[/] created. Test the connection with: netbox-porter profile test {profile.Name}")
            : L.I($"Profile [bold]{profile.Name}[/] changed. Test the connection with: netbox-porter profile test {profile.Name}"));
        return ExitCodes.Ok;
    }

    /// <summary>
    /// Reads the token from <c>--token</c>, from stdin with <c>--token-stdin</c>, or by a hidden prompt. The token is never
    /// echoed.
    /// </summary>
    private static string? ReadToken(CliHost host, ParseResult parse, Option<string?> token, Option<bool> tokenStdin, bool required)
    {
        string? value = parse.GetValue(token);
        bool fromStdin = parse.GetValue(tokenStdin);
        if (value is not null && fromStdin)
        {
            throw new ProfileException(L.T("--token and --token-stdin exclude each other."));
        }

        if (value is not null)
        {
            if (!parse.GetValue(host.Json))
            {
                host.WriteWarning(L.T("A token on the command line ends up in the shell history. Better use --token-stdin or the prompt."));
            }

            return value;
        }

        if (fromStdin)
        {
            return host.Input.ReadLine() ?? throw new ProfileException(L.T("No token was passed on stdin."));
        }

        if (!required)
        {
            return null;
        }

        if (!host.IsInteractive || parse.GetValue(host.Json))
        {
            throw new ProfileException(L.T("No token given: use --token-stdin or --token."));
        }

        return host.Out.Prompt(new TextPrompt<string>(L.T("API token:")).Secret());
    }

    private static Argument<string> NameArgument() => new("name") { Description = L.T("Name of the profile") };

    private static Option<string?> TokenOption() =>
        new("--token") { Description = L.T("API token (legacy: 40 characters, v2: nbt_…); it is asked for when omitted") };

    private static Option<bool> TokenStdinOption() => new("--token-stdin") { Description = L.T("Read the API token as the first line of stdin") };

    private static Option<string?> CaCertOption(string? description = null) =>
        new("--ca-cert") { Description = description ?? L.T("Own CA certificate (PEM or DER) to trust") };

    private static Option<int?> TimeoutOption(string? description = null) =>
        new("--timeout") { Description = description ?? L.T("Timeout in seconds (default 30)") };

    private static string TlsText(ConnectionProfile profile) =>
        profile.BaseUrl.Scheme == Uri.UriSchemeHttp ? L.T("not encrypted")
        : profile.SkipCertificateValidation ? L.T("not verified")
        : profile.CaCertificatePath is not null ? L.T("own CA")
        : L.T("verified");

    private static object ToJson(ConnectionProfile profile) => new
    {
        name = profile.Name,
        url = profile.BaseUrl.ToString(),
        tokenScheme = profile.TokenScheme,
        skipCertificateValidation = profile.SkipCertificateValidation,
        caCertificate = profile.CaCertificatePath,
        timeoutSeconds = profile.TimeoutSeconds,
    };
}
