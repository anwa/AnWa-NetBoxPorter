using System.Net.Http.Headers;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

using AnWa.NetBoxPorter.Core.Profiles;
using AnWa.NetBoxPorter.Core.Security;

namespace AnWa.NetBoxPorter.Core.Api;

/// <summary>
/// <see cref="INetBoxTransport"/> over <see cref="HttpClient"/> with the TLS settings, timeout and token of one profile.
/// The token is set only as the <c>Authorization</c> header and never logged.
/// </summary>
public sealed class HttpNetBoxTransport : INetBoxTransport
{
    private readonly HttpClient _client;
    private readonly TimeSpan _timeout;

    /// <param name="profile">Connection settings.</param>
    /// <param name="token">Decrypted token of the profile.</param>
    /// <param name="handler">Replaces the network handler (tests); the TLS settings of the profile then do not apply.</param>
    public HttpNetBoxTransport(ConnectionProfile profile, ApiToken token, HttpMessageHandler? handler = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(token);

        BaseUrl = profile.BaseUrl;
        _timeout = profile.Timeout;
        _client = new HttpClient(handler ?? CreateHandler(profile), disposeHandler: true)
        {
            // The base address ends with "/" so that relative paths are appended below a path prefix.
            BaseAddress = new Uri(profile.BaseUrl.ToString().TrimEnd('/') + "/"),
            // The timeout is applied per request (see SendAsync), so that single requests can have a longer one.
            Timeout = Timeout.InfiniteTimeSpan,
        };
        _client.DefaultRequestHeaders.Authorization = token.ToAuthorizationHeader();
        _client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        _client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("AnWa-NetBoxPorter", AppVersion.Current));
    }

    public Uri BaseUrl { get; }

    public async Task<NetBoxResponse> SendAsync(HttpMethod method, string relativePath, string? jsonBody, CancellationToken cancellationToken,
        TimeSpan? timeout = null)
    {
        TimeSpan limit = timeout ?? _timeout;
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(limit);

        using var request = new HttpRequestMessage(method, relativePath.TrimStart('/'));
        if (jsonBody is not null)
        {
            request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
        }

        try
        {
            using HttpResponseMessage response = await _client.SendAsync(request, timeoutSource.Token).ConfigureAwait(false);
            string body = await response.Content.ReadAsStringAsync(timeoutSource.Token).ConfigureAwait(false);
            return new NetBoxResponse((int)response.StatusCode, body);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new NetBoxConnectionException(
                $"{BaseUrl.Host} hat nicht innerhalb von {limit.TotalSeconds:0} Sekunden geantwortet.", ex);
        }
        catch (HttpRequestException ex)
        {
            throw new NetBoxConnectionException($"Keine Verbindung zu {BaseUrl.Host}: {Describe(ex)}", ex);
        }
    }

    public void Dispose() => _client.Dispose();

    private static string Describe(HttpRequestException ex)
    {
        if (ex.InnerException is AuthenticationException)
        {
            return "Das TLS-Zertifikat des Servers ist nicht vertrauenswürdig. Ein eigenes CA-Zertifikat im Profil angeben oder die Prüfung nur für Testsysteme abschalten.";
        }

        return ex.InnerException?.Message ?? ex.Message;
    }

    private static SocketsHttpHandler CreateHandler(ConnectionProfile profile)
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            AutomaticDecompression = System.Net.DecompressionMethods.All,
        };

        if (profile.SkipCertificateValidation)
        {
            handler.SslOptions.RemoteCertificateValidationCallback = static (_, _, _, _) => true;
        }
        else if (profile.CaCertificatePath is { } caPath)
        {
            X509Certificate2 ca = LoadCertificate(caPath);
            handler.SslOptions.RemoteCertificateValidationCallback = (_, certificate, _, errors) =>
                ValidateWithPrivateCa(certificate, errors, ca);
        }

        return handler;
    }

    /// <summary>Accepts a certificate that chains to the private CA; host name errors are never ignored.</summary>
    internal static bool ValidateWithPrivateCa(X509Certificate? certificate, SslPolicyErrors errors, X509Certificate2 ca)
    {
        if (errors == SslPolicyErrors.None)
        {
            return true;
        }

        if (certificate is null || (errors & ~SslPolicyErrors.RemoteCertificateChainErrors) != SslPolicyErrors.None)
        {
            return false;
        }

        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(ca);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        using var serverCertificate = new X509Certificate2(certificate);
        return chain.Build(serverCertificate);
    }

    private static X509Certificate2 LoadCertificate(string path)
    {
        try
        {
            string text = File.ReadAllText(path);
            return text.Contains("-----BEGIN CERTIFICATE-----", StringComparison.Ordinal)
                ? X509Certificate2.CreateFromPem(text)
                : X509CertificateLoader.LoadCertificateFromFile(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            throw new NetBoxConnectionException($"Das CA-Zertifikat „{path}“ kann nicht gelesen werden: {ex.Message}", ex);
        }
    }
}
