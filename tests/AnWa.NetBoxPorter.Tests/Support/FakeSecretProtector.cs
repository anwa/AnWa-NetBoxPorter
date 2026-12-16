using AnWa.NetBoxPorter.Core.Security;

namespace AnWa.NetBoxPorter.Tests.Support;

/// <summary>Reversible stand-in for DPAPI that also works on other platforms; the stored text never equals the plain text.</summary>
internal sealed class FakeSecretProtector : ISecretProtector
{
    private const string Prefix = "fake:";

    public string Protect(string plaintext) => Prefix + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(new string(plaintext.Reverse().ToArray())));

    public string Unprotect(string protectedValue) => protectedValue.StartsWith(Prefix, StringComparison.Ordinal)
        ? new string(System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(protectedValue[Prefix.Length..])).Reverse().ToArray())
        : throw new SecretProtectionException("cannot decrypt");
}
