using AnWa.NetBoxPorter.Core.Api;

namespace AnWa.NetBoxPorter.Tests.Support;

/// <summary>Answers requests from recorded responses by path; unknown paths get 404.</summary>
internal sealed class RecordedTransport(Uri? baseUrl = null) : INetBoxTransport
{
    private readonly Dictionary<string, Func<NetBoxResponse>> _responses = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Func<string, NetBoxResponse>> _responders = new(StringComparer.Ordinal);

    public Uri BaseUrl { get; } = baseUrl ?? new Uri("https://netbox.test");

    public List<string> Requests { get; } = [];

    /// <summary>Bodies of write requests as "METHOD path body".</summary>
    public List<string> Writes { get; } = [];

    public bool Disposed { get; private set; }

    public RecordedTransport With(string path, int statusCode, string body)
    {
        _responses[path] = () => new NetBoxResponse(statusCode, body);
        return this;
    }

    /// <summary>A response for one method only, for example POST to a list path; it takes precedence over <see cref="With(string, int, string)"/>.</summary>
    public RecordedTransport With(HttpMethod method, string path, int statusCode, string body)
    {
        _responses[$"{method} {path}"] = () => new NetBoxResponse(statusCode, body);
        return this;
    }

    /// <summary>A response computed from the request body, for one method and path.</summary>
    public RecordedTransport Answering(HttpMethod method, string path, Func<string, NetBoxResponse> responder)
    {
        _responders[$"{method} {path}"] = responder;
        return this;
    }

    public RecordedTransport WithFixture(string path, string fixture) => With(path, 200, Fixtures.Read(fixture));

    public RecordedTransport Throwing(string path, Exception exception)
    {
        _responses[path] = () => throw exception;
        return this;
    }

    public Task<NetBoxResponse> SendAsync(HttpMethod method, string relativePath, string? jsonBody, CancellationToken cancellationToken,
        TimeSpan? timeout = null)
    {
        Requests.Add($"{method} {relativePath}");
        if (jsonBody is not null)
        {
            Writes.Add($"{method} {relativePath} {jsonBody}");
        }

        if (_responders.TryGetValue($"{method} {relativePath}", out Func<string, NetBoxResponse>? responder))
        {
            return Task.FromResult(responder(jsonBody ?? string.Empty));
        }

        return Task.FromResult(_responses.TryGetValue($"{method} {relativePath}", out Func<NetBoxResponse>? response)
            || _responses.TryGetValue(relativePath, out response)
            ? response()
            : new NetBoxResponse(404, """{"detail":"Not found."}"""));
    }

    public void Dispose() => Disposed = true;
}

/// <summary>Client factory over a recorded transport.</summary>
internal sealed class RecordedClientFactory(RecordedTransport transport) : INetBoxClientFactory
{
    public NetBoxClient Create(AnWa.NetBoxPorter.Core.Profiles.ConnectionProfile profile) => new(transport);
}

internal static class Fixtures
{
    public static string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));
}
