using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace AnWa.NetBoxPorter.Core.Api;

/// <summary>Typed access to the NetBox REST API on top of an <see cref="INetBoxTransport"/>.</summary>
public sealed class NetBoxClient(INetBoxTransport transport, ILogger<NetBoxClient>? logger = null) : IDisposable
{
    private const int MaxDetailLength = 300;

    /// <summary>NetBox generates the OpenAPI schema on request, which takes a while on large instances.</summary>
    internal static readonly TimeSpan SchemaTimeout = TimeSpan.FromMinutes(3);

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

    /// <summary>Reads the OpenAPI schema of the instance (<c>/api/schema/?format=json</c>) as JSON text.</summary>
    public async Task<string> GetSchemaJsonAsync(CancellationToken cancellationToken = default)
    {
        NetBoxResponse response = await GetAsync("api/schema/?format=json", SchemaTimeout, cancellationToken).ConfigureAwait(false);
        return response.Body;
    }

    /// <summary>Reads one page of a list endpoint, for example <c>api/dcim/sites/?limit=500&amp;offset=0</c>.</summary>
    public async Task<ListPage> GetListPageAsync(string pathAndQuery, CancellationToken cancellationToken = default)
    {
        using JsonDocument document = await GetJsonAsync(pathAndQuery, cancellationToken).ConfigureAwait(false);
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("results", out JsonElement results) || results.ValueKind != JsonValueKind.Array)
        {
            throw new NetBoxApiException(200, $"Die Antwort von /{pathAndQuery} ist keine Ergebnisliste.");
        }

        int count = root.TryGetProperty("count", out JsonElement c) && c.TryGetInt32(out int total) ? total : results.GetArrayLength();
        return new ListPage(count, results.EnumerateArray().Select(r => r.Clone()).ToList());
    }

    /// <summary>Creates an object with POST to its list path, for example <c>api/dcim/sites/</c>; returns the created object.</summary>
    public Task<JsonElement> CreateAsync(string listPath, JsonNode body, CancellationToken cancellationToken = default) =>
        SendJsonAsync(HttpMethod.Post, listPath, body, cancellationToken);

    /// <summary>Changes the given fields of an object with PATCH to its path, for example <c>api/dcim/sites/4/</c>.</summary>
    public Task<JsonElement> UpdateAsync(string objectPath, JsonNode body, CancellationToken cancellationToken = default) =>
        SendJsonAsync(HttpMethod.Patch, objectPath, body, cancellationToken);

    /// <summary>Creates several objects of one type with one POST of a list; NetBox writes all or none and returns them in order.</summary>
    public Task<JsonElement> CreateManyAsync(string listPath, JsonArray bodies, CancellationToken cancellationToken = default) =>
        SendJsonAsync(HttpMethod.Post, listPath, bodies, cancellationToken);

    /// <summary>Changes several objects of one type with one PATCH of a list; every item carries its <c>id</c>. All or none.</summary>
    public Task<JsonElement> UpdateManyAsync(string listPath, JsonArray bodies, CancellationToken cancellationToken = default) =>
        SendJsonAsync(HttpMethod.Patch, listPath, bodies, cancellationToken);

    public void Dispose() => transport.Dispose();

    /// <summary>A write request. The body is never logged: it is user data and can be large.</summary>
    private async Task<JsonElement> SendJsonAsync(HttpMethod method, string path, JsonNode body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        var watch = Stopwatch.StartNew();
        NetBoxResponse response = await transport.SendAsync(method, path, body.ToJsonString(), cancellationToken).ConfigureAwait(false);
        _logger.LogDebug("{Method} {Path} -> {StatusCode} in {ElapsedMs} ms", method, path, response.StatusCode, watch.ElapsedMilliseconds);
        if (!response.IsSuccess)
        {
            throw CreateError(path, response);
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(response.Body);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            throw new NetBoxApiException(response.StatusCode, $"Die Antwort von /{path} ist kein JSON.");
        }
    }

    /// <summary>GET with logging; a non-success status becomes a <see cref="NetBoxApiException"/>.</summary>
    internal async Task<NetBoxResponse> GetAsync(string path, TimeSpan? timeout, CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        NetBoxResponse response = await transport.SendAsync(HttpMethod.Get, path, null, cancellationToken, timeout).ConfigureAwait(false);
        _logger.LogDebug("GET {Path} -> {StatusCode} in {ElapsedMs} ms", path, response.StatusCode, watch.ElapsedMilliseconds);
        return response.IsSuccess ? response : throw CreateError(path, response);
    }

    private async Task<JsonDocument> GetJsonAsync(string path, CancellationToken cancellationToken)
    {
        NetBoxResponse response = await GetAsync(path, null, cancellationToken).ConfigureAwait(false);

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
                detail = String(document.RootElement, "detail") ?? FieldErrors(document.RootElement);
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

    /// <summary>Validation errors as NetBox returns them for 400: <c>{"field": ["message", …], …}</c>.</summary>
    private static string? FieldErrors(JsonElement root)
    {
        var parts = new List<string>();
        foreach (JsonProperty property in root.EnumerateObject())
        {
            IEnumerable<string> messages = property.Value.ValueKind switch
            {
                JsonValueKind.String => [property.Value.GetString()!],
                JsonValueKind.Array => property.Value.EnumerateArray().Where(m => m.ValueKind == JsonValueKind.String).Select(m => m.GetString()!),
                _ => [],
            };
            string text = string.Join(" ", messages);
            if (text.Length > 0)
            {
                parts.Add($"{property.Name}: {text}");
            }
        }

        return parts.Count == 0 ? null : string.Join("; ", parts);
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
