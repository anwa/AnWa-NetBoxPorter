using System.Net;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

using AnWa.NetBoxPorter.Core.Api;
using AnWa.NetBoxPorter.Core.Profiles;
using AnWa.NetBoxPorter.Core.Security;
using AnWa.NetBoxPorter.Tests.Support;

namespace AnWa.NetBoxPorter.Tests;

public sealed class HttpNetBoxTransportTests
{
    private static ConnectionProfile Profile(string url = "https://netbox.test", int? timeout = null) =>
        new("test", new Uri(url), "unused", TokenScheme.Legacy, TimeoutSeconds: timeout);

    [Theory]
    [InlineData(TestTokens.Legacy, "Token")]
    [InlineData(TestTokens.V2, "Bearer")]
    public async Task AuthorizationHeaderMatchesTheTokenFormat(string token, string keyword)
    {
        var handler = new CapturingHandler();
        using var transport = new HttpNetBoxTransport(Profile(), ApiToken.Parse(token), handler);

        await transport.SendAsync(HttpMethod.Get, "api/status/", null, TestContext.Current.CancellationToken);

        HttpRequestMessage request = Assert.Single(handler.Requests);
        Assert.Equal(keyword, request.Headers.Authorization?.Scheme);
        Assert.Equal(token, request.Headers.Authorization?.Parameter);
        Assert.Contains(request.Headers.Accept, h => h.MediaType == "application/json");
        Assert.Contains(request.Headers.UserAgent, u => u.Product?.Name == "AnWa-NetBoxPorter");
    }

    [Theory]
    [InlineData("https://netbox.test", "https://netbox.test/api/status/")]
    [InlineData("https://example.com/netbox", "https://example.com/netbox/api/status/")]
    public async Task RelativePathsAreAppendedBelowThePathPrefix(string baseUrl, string expected)
    {
        var handler = new CapturingHandler();
        using var transport = new HttpNetBoxTransport(Profile(baseUrl), ApiToken.Parse(TestTokens.Legacy), handler);

        await transport.SendAsync(HttpMethod.Get, "/api/status/", null, TestContext.Current.CancellationToken);

        Assert.Equal(expected, Assert.Single(handler.Requests).RequestUri?.ToString());
    }

    [Fact]
    public async Task ResponseStatusAndBodyArePassedThrough()
    {
        var handler = new CapturingHandler(HttpStatusCode.Forbidden, """{"detail":"no"}""");
        using var transport = new HttpNetBoxTransport(Profile(), ApiToken.Parse(TestTokens.Legacy), handler);

        NetBoxResponse response = await transport.SendAsync(HttpMethod.Get, "api/status/", null, TestContext.Current.CancellationToken);

        Assert.Equal(403, response.StatusCode);
        Assert.Equal("""{"detail":"no"}""", response.Body);
        Assert.False(response.IsSuccess);
    }

    [Fact]
    public async Task ConnectionFailureBecomesConnectionExceptionWithoutToken()
    {
        var handler = new CapturingHandler(failure: new HttpRequestException("No such host is known."));
        using var transport = new HttpNetBoxTransport(Profile(), ApiToken.Parse(TestTokens.V2), handler);

        NetBoxConnectionException ex = await Assert.ThrowsAsync<NetBoxConnectionException>(
            () => transport.SendAsync(HttpMethod.Get, "api/status/", null, TestContext.Current.CancellationToken));

        Assert.Contains("netbox.test", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(TestTokens.V2, ex.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TimeoutBecomesConnectionException()
    {
        var handler = new CapturingHandler(delay: TimeSpan.FromSeconds(10));
        using var transport = new HttpNetBoxTransport(Profile(timeout: 1), ApiToken.Parse(TestTokens.Legacy), handler);

        NetBoxConnectionException ex = await Assert.ThrowsAsync<NetBoxConnectionException>(
            () => transport.SendAsync(HttpMethod.Get, "api/status/", null, TestContext.Current.CancellationToken));

        Assert.Contains("1 Sekunden", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CancellationIsNotReportedAsTimeout()
    {
        var handler = new CapturingHandler(delay: TimeSpan.FromSeconds(10));
        using var transport = new HttpNetBoxTransport(Profile(), ApiToken.Parse(TestTokens.Legacy), handler);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => transport.SendAsync(HttpMethod.Get, "api/status/", null, cancellation.Token));
    }

    [Fact]
    public void PrivateCaAcceptsCertificatesItIssued()
    {
        using RSA caKey = RSA.Create(2048);
        using X509Certificate2 ca = CreateCa(caKey, "CN=Test CA");
        using X509Certificate2 server = CreateServer(ca, caKey, "netbox.test");

        Assert.True(HttpNetBoxTransport.ValidateWithPrivateCa(server, SslPolicyErrors.RemoteCertificateChainErrors, ca));
    }

    [Fact]
    public void PrivateCaRejectsCertificatesOfAnotherCa()
    {
        using RSA caKey = RSA.Create(2048);
        using RSA otherKey = RSA.Create(2048);
        using X509Certificate2 ca = CreateCa(caKey, "CN=Test CA");
        using X509Certificate2 other = CreateCa(otherKey, "CN=Other CA");
        using X509Certificate2 server = CreateServer(other, otherKey, "netbox.test");

        Assert.False(HttpNetBoxTransport.ValidateWithPrivateCa(server, SslPolicyErrors.RemoteCertificateChainErrors, ca));
    }

    [Fact]
    public void PrivateCaNeverIgnoresHostNameMismatch()
    {
        using RSA caKey = RSA.Create(2048);
        using X509Certificate2 ca = CreateCa(caKey, "CN=Test CA");
        using X509Certificate2 server = CreateServer(ca, caKey, "netbox.test");

        Assert.False(HttpNetBoxTransport.ValidateWithPrivateCa(server,
            SslPolicyErrors.RemoteCertificateChainErrors | SslPolicyErrors.RemoteCertificateNameMismatch, ca));
    }

    private static X509Certificate2 CreateCa(RSA key, string subject)
    {
        var request = new CertificateRequest(subject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
    }

    private static X509Certificate2 CreateServer(X509Certificate2 issuer, RSA issuerKey, string host)
    {
        using RSA key = RSA.Create(2048);
        var request = new CertificateRequest($"CN={host}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(host);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(issuer, true, false));
        byte[] serial = RandomNumberGenerator.GetBytes(8);
        X509SignatureGenerator generator = X509SignatureGenerator.CreateForRSA(issuerKey, RSASignaturePadding.Pkcs1);
        return request.Create(issuer.SubjectName, generator, DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddDays(7), serial);
    }

    /// <summary>Records requests and answers without network access.</summary>
    private sealed class CapturingHandler(
        HttpStatusCode status = HttpStatusCode.OK,
        string body = "{}",
        Exception? failure = null,
        TimeSpan? delay = null) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            if (delay is { } wait)
            {
                await Task.Delay(wait, cancellationToken);
            }

            if (failure is not null)
            {
                throw failure;
            }

            return new HttpResponseMessage(status) { Content = new StringContent(body) };
        }
    }
}
