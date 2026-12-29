using System.Text.RegularExpressions;

using AnWa.NetBoxPorter.Core.Localization;
using AnWa.NetBoxPorter.Core.Profiles;
using AnWa.NetBoxPorter.Core.Schema;
using AnWa.NetBoxPorter.Tests.Support;

namespace AnWa.NetBoxPorter.Tests;

public sealed partial class LocalizationTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void EveryTextHasAGermanTranslationAndNoneIsLeftOver()
    {
        HashSet<string> used = SourceTexts.Files().SelectMany(f => SourceTexts.Keys(File.ReadAllText(f))).ToHashSet(StringComparer.Ordinal);

        Assert.True(used.Count > 300);
        Assert.Empty(used.Except(L.GermanTexts.Keys));
        Assert.Empty(L.GermanTexts.Keys.Except(used));
    }

    [Fact]
    public void TranslationsUseTheSamePlaceholders() => Assert.All(L.GermanTexts, text =>
        Assert.Equal(Placeholders().Matches(text.Key).Select(m => m.Value).Order(), Placeholders().Matches(text.Value).Select(m => m.Value).Order()));

    /// <summary>A German text in the code would also appear in the English user interface. Topics of the manual have German names.</summary>
    [Fact]
    public void TheCodeContainsNoGermanTexts() => Assert.All(
        SourceTexts.Files().Where(f => Path.GetFileName(f) is not ("NetBoxMenu.Entries.cs" or "L.cs")),
        f => Assert.DoesNotMatch("[äöüÄÖÜß„]", Topics().Replace(File.ReadAllText(f), string.Empty)));

    [Fact]
    public void TheLanguageIsSavedAndDefaultsToGerman()
    {
        var store = new ProfileStore(_temp.File("settings.json"), new FakeSecretProtector());
        Assert.Equal(L.German, store.LoadLanguage());

        store.SaveLanguage(L.English);
        store.SaveTheme(UiTheme.Dark);

        Assert.Equal(L.English, store.LoadLanguage());
        Assert.Equal(L.German, L.Normalize("fr"));
        Assert.Equal(L.English, L.Normalize(" EN "));
    }

    [Fact]
    public async Task TheCommandLineSpeaksTheChosenLanguage()
    {
        string folder = _temp.File("data");
        Assert.Contains("Keine Profile vorhanden", (await CliProcess.RunAsync(folder, null, "profile", "list")).Output, StringComparison.Ordinal);
        Assert.Contains("There are no profiles", (await CliProcess.RunAsync(folder, null, "profile", "list", "--language", "en")).Output, StringComparison.Ordinal);

        (int exit, string output) = await CliProcess.RunAsync(folder, null, "language", "en");
        Assert.True(exit == 0 && output.Contains("Language: en", StringComparison.Ordinal), output);

        (int missing, string error) = await CliProcess.RunAsync(folder, null, "profile", "test", "nowhere");
        Assert.Equal(2, missing);
        Assert.Contains("There is no profile “nowhere”.", error, StringComparison.Ordinal);
        string help = (await CliProcess.RunAsync(folder, null, "--help")).Output;
        Assert.Contains("Manage and test NetBox connection profiles", help, StringComparison.Ordinal);
        Assert.DoesNotMatch("[äöüß„]", help);
        Assert.Contains("Sprache: en", (await CliProcess.RunAsync(folder, null, "--language=de", "language")).Output, StringComparison.Ordinal);
        Assert.Equal(2, (await CliProcess.RunAsync(folder, null, "profile", "list", "--language", "fr")).ExitCode);
    }

    [GeneratedRegex("HelpContext\\.Topic=\"[^\"]+\"")]
    private static partial Regex Topics();

    [GeneratedRegex(@"\{\d+[^}]*\}")]
    private static partial Regex Placeholders();
}

/// <summary>Tests that switch the language of the process; they never run together with others.</summary>
[CollectionDefinition(nameof(LanguageSwitch), DisableParallelization = true)]
public sealed class LanguageSwitch;

[Collection(nameof(LanguageSwitch))]
public sealed class LanguageSwitchTests : IDisposable
{
    public void Dispose() => L.SetLanguage(L.German);

    [Fact]
    public void TextsNumbersAndTheNetBoxMenuFollowTheLanguage()
    {
        L.SetLanguage(L.English);
        int count = 1234;
        Assert.Equal("1,234 objects", L.F($"{count:N0} objects"));
        Assert.Equal("“x”", L.Quote("x"));
        Assert.Equal(new MenuEntry("Devices", "Device Components", "Interfaces", "dcim.interface"), NetBoxMenu.EntryOf("dcim.interface"));
        Assert.Equal("Other", NetBoxMenu.EntryOf("extras.bookmark").Menu);

        L.SetLanguage(L.German);
        Assert.Equal("1.234 Objekte", L.F($"{count:N0} objects"));
        Assert.Equal("„x“", L.Quote("x"));
        Assert.Equal("Schnittstellen", NetBoxMenu.EntryOf("dcim.interface").Label);
    }
}
