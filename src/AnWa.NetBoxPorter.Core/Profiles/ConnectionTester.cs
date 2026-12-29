using AnWa.NetBoxPorter.Core.Api;
using AnWa.NetBoxPorter.Core.Security;

namespace AnWa.NetBoxPorter.Core.Profiles;

/// <summary>Outcome of a connection test.</summary>
public enum ConnectionTestOutcome
{
    /// <summary>Connected, token accepted, version supported.</summary>
    Ok,

    /// <summary>Server not reachable, TLS failure or timeout.</summary>
    ConnectionFailed,

    /// <summary>The token was rejected (401/403) or cannot be decrypted.</summary>
    AuthenticationFailed,

    /// <summary>Connected, but the NetBox version is older than <see cref="NetBoxVersion.MinimumSupported"/> or unknown.</summary>
    Unsupported,

    /// <summary>Any other API error.</summary>
    Failed,
}

/// <summary>Result of <see cref="ConnectionTester.TestAsync"/>.</summary>
public sealed record ConnectionTestResult(
    ConnectionProfile Profile,
    ConnectionTestOutcome Outcome,
    NetBoxStatus? Status,
    NetBoxUser? User,
    IReadOnlyList<string> Warnings,
    string? Error)
{
    public bool IsOk => Outcome == ConnectionTestOutcome.Ok;
}

/// <summary>
/// Tests a profile: reads <c>/api/status/</c> (version, plugins) and <c>/api/authentication-check/</c> (does the token
/// work, which user, groups and permissions). Errors become part of the result instead of exceptions.
/// </summary>
public sealed class ConnectionTester(INetBoxClientFactory clientFactory)
{
    public async Task<ConnectionTestResult> TestAsync(ConnectionProfile profile, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var warnings = new List<string>(ProfileValidation.Warnings(profile));
        NetBoxStatus? status = null;
        NetBoxUser? user = null;

        try
        {
            using NetBoxClient client = clientFactory.Create(profile);
            status = await client.GetStatusAsync(cancellationToken).ConfigureAwait(false);
            user = await client.GetCurrentUserAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (NetBoxConnectionException ex)
        {
            return new(profile, ConnectionTestOutcome.ConnectionFailed, status, user, warnings, ex.Message);
        }
        catch (NetBoxApiException ex)
        {
            ConnectionTestOutcome outcome = ex.IsAuthenticationError ? ConnectionTestOutcome.AuthenticationFailed : ConnectionTestOutcome.Failed;
            return new(profile, outcome, status, user, warnings, ex.Message);
        }
        catch (Exception ex) when (ex is SecretProtectionException or ProfileException)
        {
            return new(profile, ConnectionTestOutcome.AuthenticationFailed, status, user, warnings, ex.Message);
        }

        if (status.Plugins.Count > 0)
        {
            warnings.Add(L.F($"NetBoxPorter does not support the installed plugins ({string.Join(", ", status.Plugins.Keys)}) and ignores them on export and import."));
        }

        if (user.Groups.Count == 0 && user.Permissions.Count == 0)
        {
            warnings.Add(L.T("The user has neither groups nor directly assigned permissions. The API does not reveal whether the user is a superuser or whether the token may write."));
        }

        if (status.Version is not { } version)
        {
            return new(profile, ConnectionTestOutcome.Unsupported, status, user, warnings,
                L.F($"The NetBox version “{status.NetBoxVersion}” cannot be read."));
        }

        if (!version.IsSupported)
        {
            return new(profile, ConnectionTestOutcome.Unsupported, status, user, warnings,
                L.F($"NetBox {version} is not supported; at least {NetBoxVersion.MinimumSupported} is required."));
        }

        return new(profile, ConnectionTestOutcome.Ok, status, user, warnings, null);
    }
}
