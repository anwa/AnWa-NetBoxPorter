using System.Runtime.Versioning;
using System.Text.Json;

using AnWa.NetBoxPorter.Core.Profiles;
using AnWa.NetBoxPorter.Core.Security;
using AnWa.NetBoxPorter.Tests.Support;

namespace AnWa.NetBoxPorter.Tests;

public sealed class ProfileStoreTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    private ProfileStore CreateStore(ISecretProtector? protector = null) =>
        new(_temp.File(Path.Combine("AnWa", "NetBoxPorter", "settings.json")), protector ?? new FakeSecretProtector());

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void MissingFileMeansNoProfiles()
    {
        Assert.Empty(CreateStore().Load());
    }

    [Fact]
    public void TheThemeIsSavedWithoutTouchingTheProfiles()
    {
        ProfileStore store = CreateStore();
        Assert.Equal(UiTheme.System, store.LoadTheme());
        store.Add(new ProfileDraft("lab", "https://netbox.lab.local/"), TestTokens.V2);

        store.SaveTheme(UiTheme.Dark);

        Assert.Equal(UiTheme.Dark, CreateStore().LoadTheme());
        Assert.Equal("lab", Assert.Single(CreateStore().Load()).Name);
        Assert.Contains("\"theme\": \"dark\"", File.ReadAllText(store.SettingsFile), StringComparison.Ordinal);
    }

    [Fact]
    public void TheTreeLayoutIsSavedAndDefaultsToTheMenu()
    {
        ProfileStore store = CreateStore();
        Assert.Equal(TreeLayout.Menu, store.LoadTreeLayout());

        store.SaveTreeLayout(TreeLayout.Api);
        store.SaveTheme(UiTheme.Light);

        Assert.Equal(TreeLayout.Api, CreateStore().LoadTreeLayout());
        Assert.Equal(UiTheme.Light, CreateStore().LoadTheme());
    }

    [Fact]
    public void AnUnreadableFileMeansTheSystemTheme()
    {
        ProfileStore store = CreateStore();
        Directory.CreateDirectory(Path.GetDirectoryName(store.SettingsFile)!);
        File.WriteAllText(store.SettingsFile, "{ not json");

        Assert.Equal(UiTheme.System, store.LoadTheme());
    }

    [Fact]
    public void AddedProfileIsStoredAndReloaded()
    {
        ProfileStore store = CreateStore();

        store.Add(new ProfileDraft("lab", "https://netbox.lab.local/api/", SkipCertificateValidation: true, TimeoutSeconds: 60), TestTokens.V2);

        ConnectionProfile profile = Assert.Single(CreateStore().Load());
        Assert.Equal("lab", profile.Name);
        Assert.Equal("https://netbox.lab.local/", profile.BaseUrl.ToString());
        Assert.Equal(TokenScheme.V2, profile.TokenScheme);
        Assert.True(profile.SkipCertificateValidation);
        Assert.Equal(60, profile.TimeoutSeconds);
        Assert.Equal(TestTokens.V2, store.UnprotectToken(profile).ToAuthorizationHeader().Parameter);
    }

    [Fact]
    public void SettingsFileNeverContainsThePlainToken()
    {
        ProfileStore store = CreateStore();

        store.Add(new ProfileDraft("lab", "https://netbox.lab.local"), TestTokens.Legacy);

        string json = File.ReadAllText(store.SettingsFile);
        Assert.DoesNotContain(TestTokens.Legacy, json, StringComparison.Ordinal);
        using JsonDocument document = JsonDocument.Parse(json);
        Assert.Equal(1, document.RootElement.GetProperty("formatVersion").GetInt32());
        Assert.StartsWith("fake:", document.RootElement.GetProperty("profiles")[0].GetProperty("token").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void SettingsFileWithDpapiNeverContainsThePlainToken()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "DPAPI exists only on Windows.");
        ProfileStore store = CreateStore(new DpapiSecretProtector());

        ConnectionProfile profile = store.Add(new ProfileDraft("lab", "https://netbox.lab.local"), TestTokens.V2);

        Assert.DoesNotContain(TestTokens.V2, File.ReadAllText(store.SettingsFile), StringComparison.Ordinal);
        Assert.DoesNotContain("AbCdEf123456", File.ReadAllText(store.SettingsFile), StringComparison.Ordinal);
        Assert.Equal(TokenScheme.V2, store.UnprotectToken(profile).Scheme);
    }

    [Fact]
    public void DuplicateNamesAreRejectedCaseInsensitively()
    {
        ProfileStore store = CreateStore();
        store.Add(new ProfileDraft("Lab", "https://a.example"), TestTokens.Legacy);

        Assert.Throws<ProfileException>(() => store.Add(new ProfileDraft("lab", "https://b.example"), TestTokens.Legacy));
        Assert.Single(store.Load());
    }

    [Fact]
    public void InvalidTokenIsRejectedWithoutSaving()
    {
        ProfileStore store = CreateStore();

        ProfileException ex = Assert.Throws<ProfileException>(() => store.Add(new ProfileDraft("lab", "https://a.example"), "not-a-token"));

        Assert.DoesNotContain("not-a-token", ex.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(store.SettingsFile));
    }

    [Fact]
    public void UpdateWithoutTokenKeepsTheStoredToken()
    {
        ProfileStore store = CreateStore();
        ConnectionProfile original = store.Add(new ProfileDraft("lab", "https://a.example"), TestTokens.Legacy);

        ConnectionProfile updated = store.Update("LAB", new ProfileDraft("lab2", "https://b.example", TimeoutSeconds: 10), newToken: null);

        Assert.Equal("lab2", updated.Name);
        Assert.Equal(original.ProtectedToken, updated.ProtectedToken);
        Assert.Equal(TokenScheme.Legacy, updated.TokenScheme);
        Assert.Equal("lab2", Assert.Single(store.Load()).Name);
    }

    [Fact]
    public void UpdateWithTokenReplacesTokenAndScheme()
    {
        ProfileStore store = CreateStore();
        store.Add(new ProfileDraft("lab", "https://a.example"), TestTokens.Legacy);

        ConnectionProfile updated = store.Update("lab", new ProfileDraft("lab", "https://a.example"), TestTokens.V2);

        Assert.Equal(TokenScheme.V2, updated.TokenScheme);
        Assert.Equal(TestTokens.V2, store.UnprotectToken(store.Get("lab")).ToAuthorizationHeader().Parameter);
    }

    [Fact]
    public void RenameToAnExistingNameIsRejected()
    {
        ProfileStore store = CreateStore();
        store.Add(new ProfileDraft("a", "https://a.example"), TestTokens.Legacy);
        store.Add(new ProfileDraft("b", "https://b.example"), TestTokens.Legacy);

        Assert.Throws<ProfileException>(() => store.Update("a", new ProfileDraft("B", "https://a.example"), null));
    }

    [Fact]
    public void RemoveDeletesOnlyTheNamedProfile()
    {
        ProfileStore store = CreateStore();
        store.Add(new ProfileDraft("a", "https://a.example"), TestTokens.Legacy);
        store.Add(new ProfileDraft("b", "https://b.example"), TestTokens.Legacy);

        store.Remove("A");

        Assert.Equal("b", Assert.Single(store.Load()).Name);
        Assert.Throws<ProfileException>(() => store.Remove("a"));
    }

    [Fact]
    public void UnknownProfileIsReported()
    {
        Assert.Throws<ProfileException>(() => CreateStore().Get("missing"));
    }

    [Fact]
    public void ProfilesAreSortedByName()
    {
        ProfileStore store = CreateStore();
        store.Add(new ProfileDraft("prod", "https://p.example"), TestTokens.Legacy);
        store.Add(new ProfileDraft("Lab", "https://l.example"), TestTokens.Legacy);

        Assert.Equal(["Lab", "prod"], store.Load().Select(p => p.Name));
    }

    [Fact]
    public void WriteLeavesNoTemporaryFile()
    {
        ProfileStore store = CreateStore();
        store.Add(new ProfileDraft("a", "https://a.example"), TestTokens.Legacy);
        store.Add(new ProfileDraft("b", "https://b.example"), TestTokens.Legacy);

        Assert.Equal(["settings.json"], Directory.GetFiles(Path.GetDirectoryName(store.SettingsFile)!).Select(Path.GetFileName));
    }

    [Fact]
    public void CorruptFileIsReportedWithItsPath()
    {
        ProfileStore store = CreateStore();
        Directory.CreateDirectory(Path.GetDirectoryName(store.SettingsFile)!);
        File.WriteAllText(store.SettingsFile, "{ not json");

        ProfileException ex = Assert.Throws<ProfileException>(() => store.Load());

        Assert.Contains(store.SettingsFile, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void NewerFormatIsRefused()
    {
        ProfileStore store = CreateStore();
        Directory.CreateDirectory(Path.GetDirectoryName(store.SettingsFile)!);
        File.WriteAllText(store.SettingsFile, """{ "formatVersion": 99, "profiles": [] }""");

        Assert.Throws<ProfileException>(() => store.Load());
    }

    [Fact]
    public void UndecryptableTokenIsReported()
    {
        ProfileStore store = CreateStore();
        ConnectionProfile profile = store.Add(new ProfileDraft("a", "https://a.example"), TestTokens.Legacy);

        Assert.Throws<SecretProtectionException>(() => store.UnprotectToken(profile with { ProtectedToken = "garbage" }));
    }

    [Fact]
    public void ProfileToStringDoesNotContainTheToken()
    {
        ProfileStore store = CreateStore();
        ConnectionProfile profile = store.Add(new ProfileDraft("a", "https://a.example"), TestTokens.Legacy);

        Assert.DoesNotContain(profile.ProtectedToken, profile.ToString(), StringComparison.Ordinal);
    }
}
