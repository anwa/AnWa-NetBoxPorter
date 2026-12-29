using System.Text.RegularExpressions;

namespace AnWa.NetBoxPorter.Core.Profiles;

/// <summary>Checks and normalizes the values of a profile.</summary>
public static partial class ProfileValidation
{
    /// <summary>Checks a profile name: 1 to 64 letters, digits, dot, dash or underscore.</summary>
    public static string NormalizeName(string? name)
    {
        string value = name?.Trim() ?? string.Empty;
        if (!NamePattern().IsMatch(value))
        {
            throw new ProfileException(
                L.T("The profile name must have 1 to 64 characters and may contain only letters, digits, dot, hyphen and underscore."));
        }

        return value;
    }

    /// <summary>
    /// Checks and normalizes the NetBox base URL: absolute http or https, no query or fragment, no trailing slash and
    /// no trailing <c>/api</c> (the client adds it). A path prefix (NetBox below <c>/netbox</c>) is kept.
    /// </summary>
    public static Uri NormalizeUrl(string? url)
    {
        string value = url?.Trim() ?? string.Empty;
        if (!Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ProfileException(L.T("The URL must be a complete http or https address, for example https://netbox.example.com."));
        }

        if (uri.Query.Length > 0 || uri.Fragment.Length > 0 || uri.UserInfo.Length > 0)
        {
            throw new ProfileException(L.T("The URL must not contain credentials, query parameters or a fragment."));
        }

        string path = uri.AbsolutePath.TrimEnd('/');
        if (path.EndsWith("/api", StringComparison.OrdinalIgnoreCase))
        {
            path = path[..^4];
        }

        var builder = new UriBuilder(uri.Scheme, uri.Host, uri.IsDefaultPort ? -1 : uri.Port, path);
        return new Uri(builder.Uri.GetLeftPart(UriPartial.Path).TrimEnd('/'));
    }

    /// <summary>Checks the optional timeout in seconds.</summary>
    public static int? NormalizeTimeout(int? seconds)
    {
        if (seconds is null)
        {
            return null;
        }

        if (seconds < 1 || seconds > ConnectionProfile.MaxTimeoutSeconds)
        {
            throw new ProfileException(L.F($"The timeout must be between 1 and {ConnectionProfile.MaxTimeoutSeconds} seconds."));
        }

        return seconds;
    }

    /// <summary>Checks the optional CA certificate path; it must name an existing file.</summary>
    public static string? NormalizeCaCertificatePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        string full = Path.GetFullPath(path.Trim());
        if (!File.Exists(full))
        {
            throw new ProfileException(L.F($"The CA certificate file “{full}” does not exist."));
        }

        return full;
    }

    /// <summary>Warnings about the security of a profile, shown when it is saved and tested.</summary>
    public static IReadOnlyList<string> Warnings(ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var warnings = new List<string>();
        if (profile.BaseUrl.Scheme == Uri.UriSchemeHttp)
        {
            warnings.Add(L.T("The connection is not encrypted (http): token and data are transferred in plain text."));
        }
        else if (profile.SkipCertificateValidation)
        {
            warnings.Add(L.T("The TLS certificate is not verified. Use this for test systems only."));
        }

        return warnings;
    }

    [GeneratedRegex(@"^[A-Za-z0-9._-]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();
}
