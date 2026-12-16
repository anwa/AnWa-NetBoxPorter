namespace AnWa.NetBoxPorter.Tests.Support;

/// <summary>A directory below the system temp folder that is deleted after the test.</summary>
internal sealed class TempDirectory : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("netbox-porter-tests-").FullName;

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // Best effort; a locked file in the temp folder does not fail the test.
        }
    }
}
