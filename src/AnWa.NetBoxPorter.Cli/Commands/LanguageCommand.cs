using System.CommandLine;

using Spectre.Console;

namespace AnWa.NetBoxPorter.Cli.Commands;

/// <summary><c>language [de|en]</c> shows or saves the language of both programs; <c>--language</c> sets it for one call.</summary>
internal static class LanguageCommand
{
    private const string OptionName = "--language";

    /// <summary>The global option. Its value is read by <see cref="FromArguments"/> before the command tree exists.</summary>
    public static Option<string> Option()
    {
        var option = new Option<string>(OptionName) { Description = L.T("Language of this call: de or en"), Recursive = true };
        option.AcceptOnlyFromAmong(L.German, L.English);
        return option;
    }

    /// <summary>The value of <c>--language</c>, or null; a wrong value is reported by the command tree.</summary>
    public static string? FromArguments(IReadOnlyList<string> args)
    {
        for (int i = 0; i < args.Count && args[i] != "--"; i++)
        {
            if (args[i] == OptionName)
            {
                return i + 1 < args.Count ? args[i + 1] : null;
            }

            if (args[i].StartsWith(OptionName + "=", StringComparison.Ordinal) || args[i].StartsWith(OptionName + ":", StringComparison.Ordinal))
            {
                return args[i][(OptionName.Length + 1)..];
            }
        }

        return null;
    }

    public static Command Create(CliHost host)
    {
        var language = new Argument<string?>("language") { Description = L.T("de or en; without it the saved language is shown"), Arity = ArgumentArity.ZeroOrOne };
        language.AcceptOnlyFromAmong(L.German, L.English);
        var command = new Command("language", L.T("Show or save the language of the command line and the Windows application")) { language };
        command.SetAction(parse => CommandRunner.Run(host, parse, () =>
        {
            if (parse.GetValue(language) is { } chosen)
            {
                host.Store.SaveLanguage(chosen);
                L.SetLanguage(chosen);
            }

            string saved = host.Store.LoadLanguage();
            if (parse.GetValue(host.Json))
            {
                host.WriteJson(new { language = saved });
            }
            else
            {
                host.Out.MarkupLineInterpolated(L.I($"Language: {saved}"));
            }

            return ExitCodes.Ok;
        }));
        return command;
    }
}
