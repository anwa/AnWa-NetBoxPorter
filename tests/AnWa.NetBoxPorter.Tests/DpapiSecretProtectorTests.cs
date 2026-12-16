using System.Runtime.Versioning;

using AnWa.NetBoxPorter.Core.Security;
using AnWa.NetBoxPorter.Tests.Support;

namespace AnWa.NetBoxPorter.Tests;

// The DPAPI tests skip themselves on other platforms; the attribute tells the platform analyzer.
[SupportedOSPlatform("windows")]
public sealed class DpapiSecretProtectorTests
{
    [Fact]
    public void RoundTripRestoresTheToken()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "DPAPI exists only on Windows.");
        var protector = new DpapiSecretProtector();

        string protectedValue = protector.Protect(TestTokens.V2);

        Assert.Equal(TestTokens.V2, protector.Unprotect(protectedValue));
    }

    [Fact]
    public void ProtectedValueDoesNotContainThePlainText()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "DPAPI exists only on Windows.");
        var protector = new DpapiSecretProtector();

        string protectedValue = protector.Protect(TestTokens.Legacy);

        Assert.DoesNotContain(TestTokens.Legacy, protectedValue, StringComparison.Ordinal);
        Assert.NotEqual(protectedValue, protector.Protect(TestTokens.Legacy)); // DPAPI uses a random salt.
    }

    [Fact]
    public void TamperedValueFailsWithAClearError()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "DPAPI exists only on Windows.");
        var protector = new DpapiSecretProtector();
        byte[] data = Convert.FromBase64String(protector.Protect(TestTokens.Legacy));
        data[^1] ^= 0xFF;

        SecretProtectionException ex = Assert.Throws<SecretProtectionException>(() => protector.Unprotect(Convert.ToBase64String(data)));

        Assert.Contains("entschlüsselt", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void InvalidBase64FailsWithAClearError()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "DPAPI exists only on Windows.");

        Assert.Throws<SecretProtectionException>(() => new DpapiSecretProtector().Unprotect("not base64!"));
    }

    [Fact]
    public void UnsupportedPlatformRefusesToStoreTokens()
    {
        var protector = new UnsupportedSecretProtector();

        Assert.Throws<SecretProtectionException>(() => protector.Protect(TestTokens.Legacy));
        Assert.Throws<SecretProtectionException>(() => protector.Unprotect("x"));
    }
}
