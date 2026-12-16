using AnWa.NetBoxPorter.Core.Api;

namespace AnWa.NetBoxPorter.Tests.Support;

/// <summary>Answers requests from recorded responses by path; unknown paths get 404.</summary>
internal sealed class RecordedTransport(Uri? baseUrl = null) : INetBoxTransport
{
    private readonly Dictionary<string, Func<NetBoxResponse>> _responses = new(StringComparer.Ordinal);

    public Uri BaseUrl { get; } = baseUrl ?? new Uri("https://netbox.test");

    public List<string> Requests { get; } = [];

    public bool Disposed { get; private set; }

    public RecordedTransport With(string path, int statusCode, string body)
    {
        _responses[path] = () => new NetBoxResponse(statusCode, body);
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
        return Task.FromResult(_responses.TryGetValue(relativePath, out Func<NetBoxResponse>? response)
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
