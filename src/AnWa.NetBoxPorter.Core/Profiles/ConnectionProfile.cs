using AnWa.NetBoxPorter.Core.Security;

namespace AnWa.NetBoxPorter.Core.Profiles;

/// <summary>
/// A stored NetBox connection. The token is held only in its encrypted form (<see cref="ProtectedToken"/>); see
/// <see cref="ProfileStore.UnprotectToken"/>.
/// </summary>
/// <param name="Name">Unique name (case-insensitive).</param>
/// <param name="BaseUrl">Base URL of NetBox without <c>/api</c>, for example <c>https://netbox.example.com</c>.</param>
/// <param name="ProtectedToken">The API token, encrypted by the <see cref="ISecretProtector"/>.</param>
/// <param name="TokenScheme">Format of the token, detected when it was set.</param>
/// <param name="SkipCertificateValidation">Do not check the TLS certificate (lab systems only).</param>
/// <param name="CaCertificatePath">Optional private CA certificate (PEM or DER) to trust for this connection.</param>
/// <param name="TimeoutSeconds">Optional request timeout; <see cref="DefaultTimeoutSeconds"/> otherwise.</param>
public sealed record ConnectionProfile(
    string Name,
    Uri BaseUrl,
    string ProtectedToken,
    TokenScheme TokenScheme,
    bool SkipCertificateValidation = false,
    string? CaCertificatePath = null,
    int? TimeoutSeconds = null)
{
    public const int DefaultTimeoutSeconds = 30;

    public const int MaxTimeoutSeconds = 3600;

    /// <summary>The timeout that applies to requests of this profile.</summary>
    public TimeSpan Timeout => TimeSpan.FromSeconds(TimeoutSeconds ?? DefaultTimeoutSeconds);

    /// <summary>The token is not part of the text, not even encrypted.</summary>
    public override string ToString() => $"{Name} ({BaseUrl})";
}

/// <summary>Values of a profile as the user enters them; the token in plain text only when it is set or changed.</summary>
public sealed record ProfileDraft(
    string Name,
    string Url,
    bool SkipCertificateValidation = false,
    string? CaCertificatePath = null,
    int? TimeoutSeconds = null);

/// <summary>A profile could not be loaded, saved or validated. The message is meant for the user.</summary>
public sealed class ProfileException(string message, Exception? innerException = null) : Exception(message, innerException);
