using System.Diagnostics;
using System.Text.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace AnWa.NetBoxPorter.Core.Api;

/// <summary>Typed access to the NetBox REST API on top of an <see cref="INetBoxTransport"/>.</summary>
public sealed class NetBoxClient(INetBoxTransport transport, ILogger<NetBoxClient>? logger = null) : IDisposable
{
    private const int MaxDetailLength = 300;

    private readonly ILogger _logger = logger ?? NullLogger<NetBoxClient>.Instance;

    public Uri BaseUrl => transport.BaseUrl;

    /// <summary>Reads <c>/api/status/</c>: versions and installed plugins.</summary>
    public async Task<NetBoxStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        using JsonDocument document = await GetJsonAsync("api/status/", cancellationToken).ConfigureAwait(false);
        JsonElement root = document.RootElement;

        var plugins = new SortedDictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (root.TryGetProperty("plugins", out JsonElement pluginElement) && pluginElement.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty plugin in pluginElement.EnumerateObject())
            {
                plugins[plugin.Name] = plugin.Value.ValueKind == JsonValueKind.String ? plugin.Value.GetString() : null;
            }
        }

        return new NetBoxStatus(
            String(root, "netbox-version") ?? throw new NetBoxApiException(200, "Die Antwort von /api/status/ enthält keine NetBox-Version."),
            String(root, "netbox-full-version"),
            String(root, "python-version"),
            String(root, "django-version"),
            plugins);
    }

    /// <summary>Reads <c>/api/authentication-check/</c>: the user of the token. Fails with 401/403 for an invalid token.</summary>
    public async Task<NetBoxUser> GetCurrentUserAsync(CancellationToken cancellationToken = default)
    {
        using JsonDocument document = await GetJsonAsync("api/authentication-check/", cancellationToken).ConfigureAwait(false);
        JsonElement root = document.RootElement;
        return new NetBoxUser(
            root.TryGetProperty("id", out JsonElement id) && id.TryGetInt32(out int value) ? value : 0,
            String(root, "username") ?? String(root, "display") ?? "?",
            Names(root, "groups"),
            Names(root, "permissions"));
    }

    public void Dispose() => transport.Dispose();

    private async Task<JsonDocument> GetJsonAsync(string path, CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        NetBoxResponse response = await transport.SendAsync(HttpMethod.Get, path, null, cancellationToken).ConfigureAwait(false);
        _logger.LogDebug("GET {Path} -> {StatusCode} in {ElapsedMs} ms", path, response.StatusCode, watch.ElapsedMilliseconds);

        if (!response.IsSuccess)
        {
            throw CreateError(path, response);
        }

        try
        {
            return JsonDocument.Parse(response.Body);
        }
        catch (JsonException ex)
        {
            _logger.LogDebug(ex, "Response of {Path} is not JSON", path);
            throw new NetBoxApiException(response.StatusCode,
                $"Die Antwort von /{path} ist kein JSON. Ist die URL die Basisadresse einer NetBox-Instanz?");
        }
    }

    /// <summary>Error for a failed request, with NetBox's <c>detail</c> text when there is one.</summary>
    internal static NetBoxApiException CreateError(string path, NetBoxResponse response)
    {
        string? detail = null;
        try
        {
            using JsonDocument document = JsonDocument.Parse(response.Body);
            if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                detail = String(document.RootElement, "detail");
            }
        }
        catch (JsonException)
        {
            // Not JSON, for example an HTML error page of a proxy; the status code says enough.
        }

        if (detail is { Length: > MaxDetailLength })
        {
            detail = detail[..MaxDetailLength] + "…";
        }

        string reason = response.StatusCode switch
        {
            401 => "Anmeldung abgelehnt (Token ungültig, abgelaufen oder deaktiviert)",
            403 => "Zugriff verweigert (Token ungültig, abgelaufen, ohne Berechtigung oder für diese IP-Adresse nicht zugelassen)",
            404 => "Nicht gefunden (stimmt die Basis-URL?)",
            >= 500 => "Serverfehler in NetBox",
            _ => "Anfrage fehlgeschlagen",
        };

        string message = $"/{path}: HTTP {response.StatusCode} – {reason}" + (detail is null ? "." : $": {detail}");
        return new NetBoxApiException(response.StatusCode, message);
    }

    private static string? String(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static List<string> Names(JsonElement element, string name)
    {
        var names = new List<string>();
        if (element.TryGetProperty(name, out JsonElement array) && array.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in array.EnumerateArray())
            {
                string? text = item.ValueKind == JsonValueKind.Object ? String(item, "name") ?? String(item, "display") : null;
                if (text is not null)
                {
                    names.Add(text);
                }
            }
        }

        return names;
    }
}
