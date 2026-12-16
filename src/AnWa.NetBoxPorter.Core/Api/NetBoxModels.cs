namespace AnWa.NetBoxPorter.Core.Api;

/// <summary>Content of <c>/api/status/</c>.</summary>
/// <param name="NetBoxVersion">Value of <c>netbox-version</c>.</param>
/// <param name="FullVersion">Value of <c>netbox-full-version</c>, if present.</param>
/// <param name="PythonVersion">Value of <c>python-version</c>.</param>
/// <param name="DjangoVersion">Value of <c>django-version</c>.</param>
/// <param name="Plugins">Installed plugins: name to version (the version may be missing).</param>
public sealed record NetBoxStatus(
    string NetBoxVersion,
    string? FullVersion,
    string? PythonVersion,
    string? DjangoVersion,
    IReadOnlyDictionary<string, string?> Plugins)
{
    /// <summary>The parsed version, or null when NetBox reported none that can be read.</summary>
    public NetBoxVersion? Version => Api.NetBoxVersion.TryParse(NetBoxVersion, out NetBoxVersion version) ? version : null;
}

/// <summary>
/// The user the token belongs to, from <c>/api/authentication-check/</c>. NetBox reports groups and directly assigned
/// object permissions here, but not whether the user is a superuser or whether the token may write.
/// </summary>
public sealed record NetBoxUser(
    int Id,
    string Username,
    IReadOnlyList<string> Groups,
    IReadOnlyList<string> Permissions);

/// <summary>One page of a list endpoint.</summary>
/// <param name="Count">Total number of objects that match the query.</param>
/// <param name="Results">The objects of this page.</param>
public sealed record ListPage(int Count, IReadOnlyList<System.Text.Json.JsonElement> Results);
