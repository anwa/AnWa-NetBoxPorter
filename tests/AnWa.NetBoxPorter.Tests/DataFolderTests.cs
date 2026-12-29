using System.Diagnostics;
using System.Text;

using AnWa.NetBoxPorter.Core.Profiles;
using AnWa.NetBoxPorter.Tests.Support;

namespace AnWa.NetBoxPorter.Tests;

/// <summary>The environment variable that replaces the data folder, in the path rules and in the real command-line program.</summary>
public sealed class DataFolderTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void WithoutAValueTheDefaultFoldersAreUsed(string? value)
    {
        string end = Path.Combine("AnWa", "NetBoxPorter");
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), end), AppPaths.SettingsDirectoryFor(value));
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), end, "schema-cache"),
            AppPaths.SchemaCacheDirectoryFor(value));
    }

    [Fact]
    public void AValueReplacesBothFoldersAndMayBeRelative()
    {
        Assert.Equal(_temp.Path, AppPaths.SettingsDirectoryFor(_temp.Path));
        Assert.Equal(Path.Combine(_temp.Path, "schema-cache"), AppPaths.SchemaCacheDirectoryFor(_temp.Path));
        Assert.Equal(Path.Combine(Environment.CurrentDirectory, "data"), AppPaths.SettingsDirectoryFor("data"));
    }

    [Fact]
    public async Task TheCommandLineUsesTheFolderAndNeverWritesTheTokenInPlainText()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Tokens are stored only on Windows.");
        string folder = _temp.File("new data folder");

        (int addExit, string addOutput) = await RunAsync(folder, TestTokens.V2,
            "profile", "add", "--name", "folder-test", "--url", "https://netbox.example.com", "--token-stdin");
        (int listExit, string listOutput) = await RunAsync(folder, null, "profile", "list", "--json");

        Assert.True(addExit == 0, addOutput);
        Assert.True(listExit == 0, listOutput);
        Assert.Contains("folder-test", listOutput, StringComparison.Ordinal);
        Assert.Equal([Path.Combine(folder, "settings.json")], Directory.GetFiles(folder, "*", SearchOption.AllDirectories));

        string secret = TestTokens.V2.Split('.')[^1];
        string settings = await File.ReadAllTextAsync(Path.Combine(folder, "settings.json"), TestContext.Current.CancellationToken);
        Assert.Contains("folder-test", settings, StringComparison.Ordinal);
        foreach (string text in new[] { settings, addOutput, listOutput })
        {
            Assert.DoesNotContain(TestTokens.V2, text, StringComparison.Ordinal);
            Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
            Assert.DoesNotContain(Convert.ToBase64String(Encoding.UTF8.GetBytes(TestTokens.V2)), text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AFolderThatCannotBeCreatedIsReported()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Tokens are stored only on Windows.");
        string file = _temp.File("not-a-folder");
        await File.WriteAllTextAsync(file, "x", TestContext.Current.CancellationToken);

        (int exit, string output) = await RunAsync(file, TestTokens.V2,
            "profile", "add", "--name", "folder-test", "--url", "https://netbox.example.com", "--token-stdin");

        Assert.Equal(2, exit);
        Assert.Contains("Einstellungsdatei", output, StringComparison.Ordinal);
        Assert.DoesNotContain(TestTokens.V2, output, StringComparison.Ordinal);
    }

    private static async Task<(int ExitCode, string Output)> RunAsync(string dataFolder, string? input, params string[] arguments)
    {
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "netbox-porter.dll"));
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment[AppPaths.OverrideVariable] = dataFolder;
        using Process process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync(cancellation);
        Task<string> error = process.StandardError.ReadToEndAsync(cancellation);
        if (input is not null)
        {
            await process.StandardInput.WriteLineAsync(input.AsMemory(), cancellation);
        }

        process.StandardInput.Close();
        await process.WaitForExitAsync(cancellation);
        return (process.ExitCode, await output + await error);
    }
}
