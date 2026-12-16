using System.CommandLine;

using AnWa.NetBoxPorter.Core.Api;
using AnWa.NetBoxPorter.Core.Profiles;
using AnWa.NetBoxPorter.Core.Security;

using Spectre.Console;

namespace AnWa.NetBoxPorter.Cli.Commands;

/// <summary><c>profile list|add|edit|remove|test</c>: manage and test NetBox connection profiles.</summary>
internal static class ProfileCommands
{
    public static Command Create(CliHost host) => new("profile", "NetBox-Verbindungsprofile verwalten und testen")
    {
        List(host),
        Add(host),
        Edit(host),
        Remove(host),
        Test(host),
    };

    private static Command List(CliHost host)
    {
        var command = new Command("list", "Alle Profile anzeigen");
        command.SetAction(parse => Run(host, parse, () =>
        {
            IReadOnlyList<ConnectionProfile> profiles = host.Store.Load();
            if (parse.GetValue(host.Json))
            {
                host.WriteJson(profiles.Select(ToJson));
                return ExitCodes.Ok;
            }

            if (profiles.Count == 0)
            {
                host.Out.MarkupLine("Keine Profile vorhanden. Anlegen mit [bold]netbox-porter profile add[/].");
                return ExitCodes.Ok;
            }

            var table = new Table().AddColumns("Name", "URL", "Token", "TLS", "Timeout");
            foreach (ConnectionProfile profile in profiles)
            {
                table.AddRow(
                    Markup.Escape(profile.Name),
                    Markup.Escape(profile.BaseUrl.ToString()),
                    profile.TokenScheme == TokenScheme.V2 ? "v2 (Bearer)" : "alt (Token)",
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
        var name = new Option<string>("--name", "-n") { Description = "Eindeutiger Profilname", Required = true };
        var url = new Option<string>("--url") { Description = "Basis-URL von NetBox, z. B. https://netbox.example.com", Required = true };
        var token = TokenOption();
        var tokenStdin = TokenStdinOption();
        var skipTls = new Option<bool>("--skip-tls-verify") { Description = "TLS-Zertifikat nicht prüfen (nur für Testsysteme)" };
        var caCert = CaCertOption();
        var timeout = TimeoutOption();

        var command = new Command("add", "Neues Profil anlegen") { name, url, token, tokenStdin, skipTls, caCert, timeout };
        command.SetAction(parse => Run(host, parse, () =>
        {
            string? secret = ReadToken(host, parse, token, tokenStdin, required: true);
            var draft = new ProfileDraft(
                parse.GetValue(name)!,
                parse.GetValue(url)!,
                parse.GetValue(skipTls),
                parse.GetValue(caCert),
                parse.GetValue(timeout));
            ConnectionProfile profile = host.Store.Add(draft, secret!);
            return Saved(host, parse, profile, "angelegt");
        }));
        return command;
    }

    private static Command Edit(CliHost host)
    {
        var name = NameArgument();
        var newName = new Option<string?>("--new-name") { Description = "Neuer Profilname" };
        var url = new Option<string?>("--url") { Description = "Neue Basis-URL" };
        var token = TokenOption();
        var tokenStdin = TokenStdinOption();
        var skipTls = new Option<bool?>("--skip-tls-verify") { Description = "TLS-Zertifikat nicht prüfen: true oder false" };
        var caCert = CaCertOption("Pfad zum CA-Zertifikat; leerer Text entfernt es");
        var timeout = TimeoutOption("Timeout in Sekunden; 0 setzt den Standardwert");

        var command = new Command("edit", "Profil ändern; nicht angegebene Werte bleiben erhalten")
        {
            name, newName, url, token, tokenStdin, skipTls, caCert, timeout,
        };
        command.SetAction(parse => Run(host, parse, () =>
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
            return Saved(host, parse, profile, "geändert");
        }));
        return command;
    }

    private static Command Remove(CliHost host)
    {
        var name = NameArgument();
        var yes = new Option<bool>("--yes", "-y") { Description = "Ohne Rückfrage entfernen" };
        var command = new Command("remove", "Profil entfernen") { name, yes };
        command.SetAction(parse => Run(host, parse, () =>
        {
            ConnectionProfile profile = host.Store.Get(parse.GetValue(name)!);
            if (!parse.GetValue(yes))
            {
                if (!host.IsInteractive || parse.GetValue(host.Json))
                {
                    host.WriteError("Ohne Rückfrage nur mit --yes.");
                    return ExitCodes.InvalidUsage;
                }

                if (!host.Out.Confirm($"Profil „{Markup.Escape(profile.Name)}“ entfernen?", defaultValue: false))
                {
                    host.Out.MarkupLine("Nichts geändert.");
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
                host.Out.MarkupLineInterpolated($"Profil [bold]{profile.Name}[/] entfernt.");
            }

            return ExitCodes.Ok;
        }));
        return command;
    }

    private static Command Test(CliHost host)
    {
        var name = NameArgument();
        var command = new Command("test", "Verbindung, NetBox-Version, Plugins und Benutzer des Tokens prüfen") { name };
        command.SetAction((parse, cancellationToken) => RunAsync(host, parse, async () =>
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
        grid.AddRow("Profil", Markup.Escape(result.Profile.Name));
        grid.AddRow("URL", Markup.Escape(result.Profile.BaseUrl.ToString()));
        grid.AddRow("Token", result.Profile.TokenScheme == TokenScheme.V2 ? "v2 (Bearer)" : "alt (Token)");
        if (result.Status is { } status)
        {
            grid.AddRow("NetBox", Markup.Escape(status.FullVersion ?? status.NetBoxVersion));
            grid.AddRow("Python / Django", Markup.Escape($"{status.PythonVersion ?? "?"} / {status.DjangoVersion ?? "?"}"));
            grid.AddRow("Plugins", status.Plugins.Count == 0
                ? "keine"
                : Markup.Escape(string.Join(", ", status.Plugins.Select(p => p.Value is null ? p.Key : $"{p.Key} {p.Value}"))));
        }

        if (result.User is { } user)
        {
            grid.AddRow("Benutzer", Markup.Escape(user.Username));
            grid.AddRow("Gruppen", user.Groups.Count == 0 ? "keine" : Markup.Escape(string.Join(", ", user.Groups)));
            grid.AddRow("Berechtigungen", user.Permissions.Count == 0 ? "keine direkt zugewiesen" : Markup.Escape(string.Join(", ", user.Permissions)));
        }

        host.Out.Write(grid);
        foreach (string warning in result.Warnings)
        {
            host.WriteWarning(warning);
        }

        if (result.IsOk)
        {
            host.Out.MarkupLine("[green]OK[/] – Verbindung und Token funktionieren.");
        }
        else
        {
            host.WriteError(result.Error ?? result.Outcome.ToString());
        }
    }

    private static int Saved(CliHost host, ParseResult parse, ConnectionProfile profile, string verb)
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

        host.Out.MarkupLineInterpolated($"Profil [bold]{profile.Name}[/] {verb}. Verbindung prüfen mit: netbox-porter profile test {profile.Name}");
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
            throw new ProfileException("--token und --token-stdin schließen sich aus.");
        }

        if (value is not null)
        {
            if (!parse.GetValue(host.Json))
            {
                host.WriteWarning("Ein Token in der Befehlszeile landet im Verlauf der Shell. Besser --token-stdin oder die Abfrage verwenden.");
            }

            return value;
        }

        if (fromStdin)
        {
            return host.Input.ReadLine() ?? throw new ProfileException("Auf stdin wurde kein Token übergeben.");
        }

        if (!required)
        {
            return null;
        }

        if (!host.IsInteractive || parse.GetValue(host.Json))
        {
            throw new ProfileException("Kein Token angegeben: --token-stdin oder --token verwenden.");
        }

        return host.Out.Prompt(new TextPrompt<string>("API-Token:").Secret());
    }

    private static Argument<string> NameArgument() => new("name") { Description = "Name des Profils" };

    private static Option<string?> TokenOption() =>
        new("--token") { Description = "API-Token (alt: 40 Zeichen, v2: nbt_…); ohne Angabe wird er abgefragt" };

    private static Option<bool> TokenStdinOption() => new("--token-stdin") { Description = "API-Token als erste Zeile von stdin lesen" };

    private static Option<string?> CaCertOption(string description = "Eigenes CA-Zertifikat (PEM oder DER), dem vertraut wird") =>
        new("--ca-cert") { Description = description };

    private static Option<int?> TimeoutOption(string description = "Timeout in Sekunden (Standard 30)") =>
        new("--timeout") { Description = description };

    private static string TlsText(ConnectionProfile profile) =>
        profile.BaseUrl.Scheme == Uri.UriSchemeHttp ? "unverschlüsselt"
        : profile.SkipCertificateValidation ? "nicht geprüft"
        : profile.CaCertificatePath is not null ? "eigene CA"
        : "geprüft";

    private static object ToJson(ConnectionProfile profile) => new
    {
        name = profile.Name,
        url = profile.BaseUrl.ToString(),
        tokenScheme = profile.TokenScheme,
        skipCertificateValidation = profile.SkipCertificateValidation,
        caCertificate = profile.CaCertificatePath,
        timeoutSeconds = profile.TimeoutSeconds,
    };

    private static int Run(CliHost host, ParseResult parse, Func<int> action) =>
        RunAsync(host, parse, () => Task.FromResult(action())).GetAwaiter().GetResult();

    /// <summary>Maps the expected errors to exit codes; everything else reaches the handler in <see cref="CliApp"/>.</summary>
    private static async Task<int> RunAsync(CliHost host, ParseResult parse, Func<Task<int>> action)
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
    }

    private static int Fail(CliHost host, ParseResult parse, string message, int exitCode)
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
