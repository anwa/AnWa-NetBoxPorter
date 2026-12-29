using System.Text.Json;
using System.Text.Json.Serialization;

using AnWa.NetBoxPorter.Core.Security;

namespace AnWa.NetBoxPorter.Core.Profiles;

/// <summary>
/// Reads and writes the connection profiles in the settings file. Tokens are stored only encrypted; the file is written
/// atomically (temporary file, then replace).
/// </summary>
public sealed class ProfileStore(string settingsFile, ISecretProtector protector)
{
    private const int CurrentFormatVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly Lock _lock = new();

    /// <summary>Store at the default location with the platform's secret protector.</summary>
    public static ProfileStore CreateDefault() => new(AppPaths.SettingsFile, SecretProtectors.CreateDefault());

    /// <summary>Path of the settings file.</summary>
    public string SettingsFile { get; } = settingsFile;

    /// <summary>All profiles, sorted by name. A missing file means no profiles.</summary>
    public IReadOnlyList<ConnectionProfile> Load()
    {
        lock (_lock)
        {
            return ReadDocument().Profiles.Select(ToProfile).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    /// <summary>The profile with this name (case-insensitive).</summary>
    /// <exception cref="ProfileException">No such profile.</exception>
    public ConnectionProfile Get(string name) =>
        Load().FirstOrDefault(p => string.Equals(p.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase))
        ?? throw new ProfileException(L.F($"There is no profile “{name}”."));

    /// <summary>Adds a profile; the token is checked and encrypted.</summary>
    public ConnectionProfile Add(ProfileDraft draft, string token)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ApiToken apiToken = ParseToken(token);
        lock (_lock)
        {
            SettingsDocument document = ReadDocument();
            ConnectionProfile profile = Build(draft, Protect(apiToken), apiToken.Scheme);
            EnsureUniqueName(document, profile.Name, except: null);
            document.Profiles.Add(ToStored(profile));
            WriteDocument(document);
            return profile;
        }
    }

    /// <summary>Changes a profile, including its name. Without <paramref name="newToken"/> the stored token is kept.</summary>
    public ConnectionProfile Update(string name, ProfileDraft draft, string? newToken)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ApiToken? apiToken = string.IsNullOrWhiteSpace(newToken) ? null : ParseToken(newToken);
        lock (_lock)
        {
            SettingsDocument document = ReadDocument();
            int index = IndexOf(document, name);
            StoredProfile existing = document.Profiles[index];
            ConnectionProfile profile = apiToken is null
                ? Build(draft, existing.Token, existing.TokenScheme)
                : Build(draft, Protect(apiToken), apiToken.Scheme);
            EnsureUniqueName(document, profile.Name, except: index);
            document.Profiles[index] = ToStored(profile);
            WriteDocument(document);
            return profile;
        }
    }

    /// <summary>Removes a profile.</summary>
    public void Remove(string name)
    {
        lock (_lock)
        {
            SettingsDocument document = ReadDocument();
            document.Profiles.RemoveAt(IndexOf(document, name));
            WriteDocument(document);
        }
    }

    /// <summary>The colour theme of the Windows application; <see cref="UiTheme.System"/> when none is saved or the file cannot be read.</summary>
    public UiTheme LoadTheme()
    {
        lock (_lock)
        {
            try
            {
                return ReadDocument().Theme;
            }
            catch (ProfileException)
            {
                return UiTheme.System;
            }
        }
    }

    /// <summary>Saves the colour theme of the Windows application; the profiles stay as they are.</summary>
    public void SaveTheme(UiTheme theme)
    {
        lock (_lock)
        {
            SettingsDocument document = ReadDocument();
            document.Theme = theme;
            WriteDocument(document);
        }
    }

    /// <summary>Language of both programs, <c>de</c> or <c>en</c>; German when none is saved or the file cannot be read.</summary>
    public string LoadLanguage()
    {
        lock (_lock)
        {
            try
            {
                return L.Normalize(ReadDocument().Language);
            }
            catch (ProfileException)
            {
                return L.German;
            }
        }
    }

    /// <summary>Saves the language of both programs; the profiles stay as they are.</summary>
    public void SaveLanguage(string language)
    {
        lock (_lock)
        {
            SettingsDocument document = ReadDocument();
            document.Language = L.Normalize(language);
            WriteDocument(document);
        }
    }

    /// <summary>How the Windows application shows object types; <see cref="TreeLayout.Menu"/> when none is saved or the file cannot be read.</summary>
    public TreeLayout LoadTreeLayout()
    {
        lock (_lock)
        {
            try
            {
                return ReadDocument().TreeLayout;
            }
            catch (ProfileException)
            {
                return TreeLayout.Menu;
            }
        }
    }

    /// <summary>Saves how the Windows application shows object types; the profiles stay as they are.</summary>
    public void SaveTreeLayout(TreeLayout layout)
    {
        lock (_lock)
        {
            SettingsDocument document = ReadDocument();
            document.TreeLayout = layout;
            WriteDocument(document);
        }
    }

    /// <summary>Decrypts the token of a profile for a connection.</summary>
    public ApiToken UnprotectToken(ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        try
        {
            return ApiToken.Parse(protector.Unprotect(profile.ProtectedToken));
        }
        catch (FormatException ex)
        {
            throw new ProfileException(L.F($"The stored token of the profile “{profile.Name}” is invalid. Please set it again."), ex);
        }
    }

    private static ApiToken ParseToken(string? token)
    {
        try
        {
            return ApiToken.Parse(token);
        }
        catch (FormatException ex)
        {
            throw new ProfileException(ex.Message, ex);
        }
    }

    private string Protect(ApiToken token) => protector.Protect(token.Value);

    private static ConnectionProfile Build(ProfileDraft draft, string protectedToken, TokenScheme scheme) => new(
        ProfileValidation.NormalizeName(draft.Name),
        ProfileValidation.NormalizeUrl(draft.Url),
        protectedToken,
        scheme,
        draft.SkipCertificateValidation,
        ProfileValidation.NormalizeCaCertificatePath(draft.CaCertificatePath),
        ProfileValidation.NormalizeTimeout(draft.TimeoutSeconds));

    private static void EnsureUniqueName(SettingsDocument document, string name, int? except)
    {
        for (int i = 0; i < document.Profiles.Count; i++)
        {
            if (i != except && string.Equals(document.Profiles[i].Name, name, StringComparison.OrdinalIgnoreCase))
            {
                throw new ProfileException(L.F($"A profile with the name “{name}” already exists."));
            }
        }
    }

    private static int IndexOf(SettingsDocument document, string name)
    {
        int index = document.Profiles.FindIndex(p => string.Equals(p.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase));
        return index >= 0 ? index : throw new ProfileException(L.F($"There is no profile “{name}”."));
    }

    private SettingsDocument ReadDocument()
    {
        if (!File.Exists(SettingsFile))
        {
            return new SettingsDocument();
        }

        try
        {
            using FileStream stream = File.OpenRead(SettingsFile);
            SettingsDocument document = JsonSerializer.Deserialize<SettingsDocument>(stream, JsonOptions) ?? new SettingsDocument();
            if (document.FormatVersion > CurrentFormatVersion)
            {
                throw new ProfileException(
                    L.F($"The settings file “{SettingsFile}” is from a newer version of NetBoxPorter (format {document.FormatVersion})."));
            }

            return document;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            throw new ProfileException(L.F($"The settings file “{SettingsFile}” cannot be read: {ex.Message}"), ex);
        }
    }

    private void WriteDocument(SettingsDocument document)
    {
        document.FormatVersion = CurrentFormatVersion;
        string temporary = SettingsFile + ".tmp";
        try
        {
            if (Path.GetDirectoryName(SettingsFile) is { Length: > 0 } directory)
            {
                Directory.CreateDirectory(directory);
            }

            using (FileStream stream = File.Create(temporary))
            {
                JsonSerializer.Serialize(stream, document, JsonOptions);
            }

            File.Move(temporary, SettingsFile, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }

            throw new ProfileException(L.F($"The settings file “{SettingsFile}” cannot be written: {ex.Message}"), ex);
        }
    }

    private static ConnectionProfile ToProfile(StoredProfile stored) => new(
        stored.Name,
        new Uri(stored.Url),
        stored.Token,
        stored.TokenScheme,
        stored.SkipCertificateValidation,
        stored.CaCertificate,
        stored.TimeoutSeconds);

    private static StoredProfile ToStored(ConnectionProfile profile) => new()
    {
        Name = profile.Name,
        Url = profile.BaseUrl.ToString(),
        Token = profile.ProtectedToken,
        TokenScheme = profile.TokenScheme,
        SkipCertificateValidation = profile.SkipCertificateValidation,
        CaCertificate = profile.CaCertificatePath,
        TimeoutSeconds = profile.TimeoutSeconds,
    };

    /// <summary>Layout of <c>settings.json</c>.</summary>
    private sealed class SettingsDocument
    {
        public int FormatVersion { get; set; } = CurrentFormatVersion;

        public UiTheme Theme { get; set; }

        public TreeLayout TreeLayout { get; set; }

        public string? Language { get; set; }

        public List<StoredProfile> Profiles { get; set; } = [];
    }

    private sealed class StoredProfile
    {
        public string Name { get; set; } = string.Empty;

        public string Url { get; set; } = string.Empty;

        /// <summary>Encrypted token (DPAPI, Base64).</summary>
        public string Token { get; set; } = string.Empty;

        public TokenScheme TokenScheme { get; set; }

        public bool SkipCertificateValidation { get; set; }

        public string? CaCertificate { get; set; }

        public int? TimeoutSeconds { get; set; }
    }
}
