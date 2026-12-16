namespace AnWa.NetBoxPorter.Core.Profiles;

/// <summary>Per-user locations of NetBoxPorter files.</summary>
public static class AppPaths
{
    /// <summary><c>%APPDATA%\AnWa\NetBoxPorter</c> on Windows, the platform equivalent elsewhere.</summary>
    public static string SettingsDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AnWa", "NetBoxPorter");

    /// <summary>The settings file with the connection profiles.</summary>
    public static string SettingsFile { get; } = Path.Combine(SettingsDirectory, "settings.json");
}
