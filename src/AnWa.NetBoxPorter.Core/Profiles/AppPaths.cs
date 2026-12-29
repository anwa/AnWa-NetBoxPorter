namespace AnWa.NetBoxPorter.Core.Profiles;

/// <summary>
/// Per-user locations of NetBoxPorter files. The environment variable <see cref="OverrideVariable"/> replaces them with
/// one folder, which test runs use so that they never touch the user's data.
/// </summary>
public static class AppPaths
{
    /// <summary>Environment variable with the data folder for settings and schema cache; empty means the default locations.</summary>
    public const string OverrideVariable = "ANWA_NETBOXPORTER_DATA";

    private static readonly string? DataFolder = Environment.GetEnvironmentVariable(OverrideVariable);

    /// <summary><c>%APPDATA%\AnWa\NetBoxPorter</c> on Windows, the platform equivalent elsewhere, or the replaced data folder.</summary>
    public static string SettingsDirectory { get; } = SettingsDirectoryFor(DataFolder);

    /// <summary>The settings file with the connection profiles.</summary>
    public static string SettingsFile { get; } = Path.Combine(SettingsDirectory, "settings.json");

    /// <summary>
    /// <c>%LOCALAPPDATA%\AnWa\NetBoxPorter\schema-cache</c> on Windows, the platform equivalent elsewhere, or
    /// <c>schema-cache</c> in the replaced data folder.
    /// </summary>
    public static string SchemaCacheDirectory { get; } = SchemaCacheDirectoryFor(DataFolder);

    /// <summary>The settings folder for a value of <see cref="OverrideVariable"/>; a relative path starts at the current folder.</summary>
    public static string SettingsDirectoryFor(string? dataFolder) =>
        string.IsNullOrWhiteSpace(dataFolder) ? Default(Environment.SpecialFolder.ApplicationData) : Path.GetFullPath(dataFolder);

    /// <summary>The schema cache folder for a value of <see cref="OverrideVariable"/>.</summary>
    public static string SchemaCacheDirectoryFor(string? dataFolder) => Path.Combine(
        string.IsNullOrWhiteSpace(dataFolder) ? Default(Environment.SpecialFolder.LocalApplicationData) : Path.GetFullPath(dataFolder),
        "schema-cache");

    private static string Default(Environment.SpecialFolder root) =>
        Path.Combine(Environment.GetFolderPath(root), "AnWa", "NetBoxPorter");
}
