namespace AnWa.NetBoxPorter.Core.Security;

/// <summary>Encrypts secrets (API tokens) for storage in the settings file.</summary>
public interface ISecretProtector
{
    /// <summary>Encrypts a secret; the result is safe to store as text.</summary>
    string Protect(string plaintext);

    /// <summary>Decrypts a value produced by <see cref="Protect"/>.</summary>
    /// <exception cref="SecretProtectionException">The value cannot be decrypted for the current user.</exception>
    string Unprotect(string protectedValue);
}

/// <summary>A secret could not be encrypted or decrypted. The message never contains the secret.</summary>
public sealed class SecretProtectionException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>Chooses the secret protector of the platform.</summary>
public static class SecretProtectors
{
    /// <summary>DPAPI on Windows; elsewhere a protector that refuses, because tokens are only stored on Windows.</summary>
    public static ISecretProtector CreateDefault() =>
        OperatingSystem.IsWindows() ? new DpapiSecretProtector() : new UnsupportedSecretProtector();
}

/// <summary>Protector for platforms without secure token storage: every call fails with a clear message.</summary>
public sealed class UnsupportedSecretProtector : ISecretProtector
{
    private const string Message =
        "Tokens können nur unter Windows gespeichert werden (Verschlüsselung mit DPAPI). Andere Plattformen werden dafür nicht unterstützt.";

    public string Protect(string plaintext) => throw new SecretProtectionException(Message);

    public string Unprotect(string protectedValue) => throw new SecretProtectionException(Message);
}
