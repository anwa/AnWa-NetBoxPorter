namespace AnWa.NetBoxPorter.Core.Api;

/// <summary>
/// Raw HTTP access to one NetBox instance. <see cref="NetBoxClient"/> builds on it; tests replace it with recorded
/// responses.
/// </summary>
public interface INetBoxTransport : IDisposable
{
    /// <summary>Base URL of the NetBox instance (without <c>/api</c>).</summary>
    Uri BaseUrl { get; }

    /// <summary>Sends a request to a path relative to the base URL, for example <c>api/status/</c>.</summary>
    /// <param name="method">HTTP method.</param>
    /// <param name="relativePath">Path and query relative to the base URL.</param>
    /// <param name="jsonBody">JSON request body, or null.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <param name="timeout">Replaces the timeout of the profile for this request, for slow requests such as the schema.</param>
    /// <exception cref="NetBoxConnectionException">The server could not be reached or did not answer in time.</exception>
    Task<NetBoxResponse> SendAsync(HttpMethod method, string relativePath, string? jsonBody, CancellationToken cancellationToken,
        TimeSpan? timeout = null);
}

/// <summary>Status code and body of a NetBox response.</summary>
public sealed record NetBoxResponse(int StatusCode, string Body)
{
    public bool IsSuccess => StatusCode is >= 200 and < 300;
}

/// <summary>The server could not be reached, TLS failed or the request timed out. The message is meant for the user.</summary>
public sealed class NetBoxConnectionException(string message, Exception? innerException = null) : Exception(message, innerException);

/// <summary>NetBox answered with an error status. The message is meant for the user and never contains the token.</summary>
public sealed class NetBoxApiException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;

    /// <summary>401 or 403: the token is invalid, expired, restricted or lacks permission.</summary>
    public bool IsAuthenticationError => StatusCode is 401 or 403;
}

/// <summary>The NetBox version of the instance is not supported. The message is meant for the user.</summary>
public sealed class NetBoxUnsupportedException(string message) : Exception(message);
