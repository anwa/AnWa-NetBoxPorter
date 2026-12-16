using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace AnWa.NetBoxPorter.Core.Security;

/// <summary>
/// Encrypts secrets with the Windows Data Protection API for the current user (<see cref="DataProtectionScope.CurrentUser"/>).
/// Only the same Windows user on the same machine can decrypt them.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class DpapiSecretProtector : ISecretProtector
{
    // Additional entropy binds the ciphertext to this application; it is not a secret.
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("AnWa.NetBoxPorter.ApiToken.v1");

    public string Protect(string plaintext)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        byte[] data = Encoding.UTF8.GetBytes(plaintext);
        try
        {
            return Convert.ToBase64String(ProtectedData.Protect(data, Entropy, DataProtectionScope.CurrentUser));
        }
        catch (CryptographicException ex)
        {
            throw new SecretProtectionException("Der Token konnte nicht verschlüsselt werden.", ex);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(data);
        }
    }

    public string Unprotect(string protectedValue)
    {
        ArgumentNullException.ThrowIfNull(protectedValue);
        try
        {
            byte[] data = ProtectedData.Unprotect(Convert.FromBase64String(protectedValue), Entropy, DataProtectionScope.CurrentUser);
            try
            {
                return Encoding.UTF8.GetString(data);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(data);
            }
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            throw new SecretProtectionException(
                "Der gespeicherte Token kann nicht entschlüsselt werden (anderer Windows-Benutzer oder anderer Rechner?). Bitte den Token im Profil neu setzen.",
                ex);
        }
    }
}
