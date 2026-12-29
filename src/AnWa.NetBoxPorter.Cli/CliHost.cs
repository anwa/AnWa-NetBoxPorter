using System.CommandLine;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

using AnWa.NetBoxPorter.Core.Api;
using AnWa.NetBoxPorter.Core.Profiles;
using AnWa.NetBoxPorter.Core.Schema;

using Microsoft.Extensions.Logging;

using Spectre.Console;

namespace AnWa.NetBoxPorter.Cli;

/// <summary>
/// What the commands need from their environment: the profile store, a client factory and the console streams. Tests
/// create it with string writers and a temporary settings file.
/// </summary>
internal sealed class CliHost(
    ProfileStore store,
    Func<ILoggerFactory, INetBoxClientFactory> clientFactory,
    TextWriter output,
    TextWriter error,
    TextReader input,
    bool isInteractive,
    SchemaCache? schemaCache = null)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public ProfileStore Store { get; } = store;

    /// <summary>Local cache of the OpenAPI schemas.</summary>
    public SchemaCache SchemaCache { get; } = schemaCache ?? SchemaCache.CreateDefault();

    /// <summary>Global option: detailed output, including the HTTP requests (never their headers) on stderr.</summary>
    /// <remarks>Options belong to one command tree, so every host creates its own.</remarks>
    public Option<bool> Verbose { get; } = new("--verbose", "-v")
    {
        Description = L.T("Detailed output with the HTTP requests on stderr"),
        Recursive = true,
    };

    /// <summary>Global option: machine-readable JSON on stdout instead of tables.</summary>
    public Option<bool> Json { get; } = new("--json")
    {
        Description = L.T("Write the result as JSON to stdout"),
        Recursive = true,
    };

    public TextReader Input { get; } = input;

    public bool IsInteractive { get; } = isInteractive;

    /// <summary>Human-readable output (stdout).</summary>
    public IAnsiConsole Out { get; } = CreateConsole(output);

    /// <summary>Errors and warnings (stderr).</summary>
    public IAnsiConsole Error { get; } = CreateConsole(error);

    /// <summary>Raw stdout for <c>--json</c>.</summary>
    public TextWriter Output { get; } = output;

    /// <summary>Creates the client factory with logging to stderr when <paramref name="verbose"/> is set.</summary>
    public INetBoxClientFactory CreateClientFactory(bool verbose) => clientFactory(CreateLoggerFactory(verbose));

    public void WriteJson<T>(T value) => Output.WriteLine(JsonSerializer.Serialize(value, JsonOptions));

    public void WriteError(string message) => Error.MarkupLineInterpolated(L.I($"[red]Error:[/] {message}"));

    public void WriteWarning(string message) => Error.MarkupLineInterpolated(L.I($"[yellow]Warning:[/] {message}"));

    private ILoggerFactory CreateLoggerFactory(bool verbose) => !verbose
        ? LoggerFactory.Create(_ => { })
        : LoggerFactory.Create(builder => builder
            .SetMinimumLevel(LogLevel.Debug)
            .AddSimpleConsole(options => options.SingleLine = true)
            .AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace));

    private static IAnsiConsole CreateConsole(TextWriter writer) => AnsiConsole.Create(new AnsiConsoleSettings
    {
        Out = new AnsiConsoleOutput(writer),
        Ansi = AnsiSupport.Detect,
        ColorSystem = ColorSystemSupport.Detect,
    });
}
