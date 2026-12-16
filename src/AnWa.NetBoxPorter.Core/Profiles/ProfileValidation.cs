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
                "Der Profilname muss 1 bis 64 Zeichen lang sein und darf nur Buchstaben, Ziffern, Punkt, Binde- und Unterstrich enthalten.");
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
            throw new ProfileException("Die URL muss eine vollständige http- oder https-Adresse sein, zum Beispiel https://netbox.example.com.");
        }

        if (uri.Query.Length > 0 || uri.Fragment.Length > 0 || uri.UserInfo.Length > 0)
        {
            throw new ProfileException("Die URL darf weder Anmeldedaten noch Abfrageparameter oder einen Anker enthalten.");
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
            throw new ProfileException($"Das Timeout muss zwischen 1 und {ConnectionProfile.MaxTimeoutSeconds} Sekunden liegen.");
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
            throw new ProfileException($"Die CA-Zertifikatsdatei „{full}“ existiert nicht.");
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
            warnings.Add("Die Verbindung ist unverschlüsselt (http): Token und Daten werden im Klartext übertragen.");
        }
        else if (profile.SkipCertificateValidation)
        {
            warnings.Add("Das TLS-Zertifikat wird nicht geprüft. Nur für Testsysteme verwenden.");
        }

        return warnings;
    }

    [GeneratedRegex(@"^[A-Za-z0-9._-]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();
}
