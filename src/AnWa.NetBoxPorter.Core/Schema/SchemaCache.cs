using System.Security.Cryptography;
using System.Text;

using AnWa.NetBoxPorter.Core.Api;

namespace AnWa.NetBoxPorter.Core.Schema;

/// <summary>Result of <see cref="SchemaCache.GetAsync"/>.</summary>
/// <param name="Catalog">The catalog of the instance.</param>
/// <param name="FromCache">True when the schema came from the local cache instead of the server.</param>
/// <param name="CacheFile">The cache file of this NetBox version.</param>
public sealed record SchemaLoadResult(SchemaCatalog Catalog, bool FromCache, string CacheFile);

/// <summary>
/// Keeps the OpenAPI schema per NetBox version locally, because NetBox generates it on every request and it is large.
/// The key is the full NetBox version and the list of installed plugins, so a plugin change loads a new schema.
/// </summary>
public sealed class SchemaCache(string directory)
{
    /// <summary><c>%LOCALAPPDATA%\AnWa\NetBoxPorter\schema-cache</c> on Windows, the platform equivalent elsewhere.</summary>
    public static string DefaultDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AnWa", "NetBoxPorter", "schema-cache");

    public string Directory { get; } = directory;

    /// <summary>Cache with the default directory.</summary>
    public static SchemaCache CreateDefault() => new(DefaultDirectory);

    /// <summary>
    /// Reads the status of the instance, refuses unsupported versions and loads the catalog (see <see cref="GetAsync"/>).
    /// </summary>
    /// <exception cref="NetBoxUnsupportedException">The NetBox version is older than <see cref="NetBoxVersion.MinimumSupported"/>.</exception>
    public async Task<SchemaLoadResult> LoadAsync(NetBoxClient client, bool refresh, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        NetBoxStatus status = await client.GetStatusAsync(cancellationToken).ConfigureAwait(false);
        if (status.Version is not { } version)
        {
            throw new NetBoxUnsupportedException($"Die NetBox-Version „{status.NetBoxVersion}“ kann nicht gelesen werden.");
        }

        if (!version.IsSupported)
        {
            throw new NetBoxUnsupportedException($"NetBox {version} wird nicht unterstützt; mindestens {NetBoxVersion.MinimumSupported} ist nötig.");
        }

        return await GetAsync(client, status, refresh, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Loads the catalog from the cache, or from the server when it is missing, invalid or <paramref name="refresh"/> is set.</summary>
    public async Task<SchemaLoadResult> GetAsync(NetBoxClient client, NetBoxStatus status, bool refresh, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(status);

        string file = Path.Combine(Directory, KeyFor(status) + ".json");
        if (!refresh && File.Exists(file))
        {
            try
            {
                string cached = await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false);
                return new SchemaLoadResult(SchemaCatalog.Parse(cached), FromCache: true, file);
            }
            catch (Exception ex) when (ex is SchemaException or IOException)
            {
                // A damaged cache file is replaced by a fresh download.
            }
        }

        string json = await client.GetSchemaJsonAsync(cancellationToken).ConfigureAwait(false);
        SchemaCatalog catalog = SchemaCatalog.Parse(json);
        await WriteAtomicallyAsync(file, json, cancellationToken).ConfigureAwait(false);
        return new SchemaLoadResult(catalog, FromCache: false, file);
    }

    /// <summary>File name key: version text made safe, plus a short hash of the plugin list.</summary>
    internal static string KeyFor(NetBoxStatus status)
    {
        string version = status.FullVersion ?? status.NetBoxVersion;
        var safe = new StringBuilder();
        foreach (char c in version)
        {
            safe.Append(char.IsAsciiLetterOrDigit(c) || c is '.' or '-' ? c : '_');
        }

        string plugins = string.Join(";", status.Plugins.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}={p.Value}"));
        string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(plugins)))[..8];
        return $"netbox-{safe}-{hash}";
    }

    private static async Task WriteAtomicallyAsync(string file, string content, CancellationToken cancellationToken)
    {
        System.IO.Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string temporary = file + ".tmp";
        await File.WriteAllTextAsync(temporary, content, cancellationToken).ConfigureAwait(false);
        File.Move(temporary, file, overwrite: true);
    }
}
