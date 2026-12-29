using System.Text.RegularExpressions;

using AnWa.NetBoxPorter.Core.Help;
using AnWa.NetBoxPorter.Core.Localization;
using AnWa.NetBoxPorter.Tests.Support;

namespace AnWa.NetBoxPorter.Tests;

/// <summary>Checks the files of the manual, docs/manual/manual.de.md and manual.en.md.</summary>
public partial class ManualTests
{
    private static readonly string s_folder = Path.Combine(Repository.Root(), "docs", "manual");

    [Theory]
    [InlineData(L.German)]
    [InlineData(L.English)]
    public void LinksAndPicturesExist(string language)
    {
        string text = Read(language);
        string[] anchors = [.. Headings().Matches(text).Select(m => HelpBook.Anchor(m.Groups[1].Value))];
        Assert.All(Anchors().Matches(text), m => Assert.Contains(m.Groups[1].Value, anchors));

        string[] pictures = [.. Pictures().Matches(text).Select(m => m.Groups[1].Value)];
        Assert.NotEmpty(pictures);
        Assert.All(pictures, p => Assert.EndsWith($".{language}.png", p, StringComparison.Ordinal));
        Assert.Equal(pictures.Order(), Directory.EnumerateFiles(Path.Combine(s_folder, "images"), $"*.{language}.png").Select(f => $"images/{Path.GetFileName(f)}").Order());
    }

    [Fact]
    public void BothLanguagesHaveTheSameParts()
    {
        Assert.Equal(Outline(L.German), Outline(L.English));

        static string[] Outline(string language) => [.. Parts().Matches(Read(language)).Select(m => m.Value.Replace($".{language}.", ".", StringComparison.Ordinal))];
    }

    /// <summary>Only names of the application are bold, and they are its labels in the language of the manual.</summary>
    [Theory]
    [InlineData(L.German)]
    [InlineData(L.English)]
    public void BoldNamesExistInTheApplication(string language)
    {
        HashSet<string> labels = [.. language == L.German ? L.GermanTexts.Values : L.GermanTexts.Keys];
        labels.UnionWith(SourceTexts.Files().Where(f => Path.GetExtension(f) == ".xaml")
            .SelectMany(f => SameInBothLanguages().Matches(File.ReadAllText(f))).Select(m => m.Groups[1].Value));

        string[] names = [.. Bold().Matches(Read(language)).Select(m => m.Groups[1].Value)];
        Assert.True(names.Length > 40);
        Assert.All(names, name => Assert.Contains(name, labels));
    }

    private static string Read(string language) => File.ReadAllText(Path.Combine(s_folder, $"manual.{language}.md")).ReplaceLineEndings("\n");

    [GeneratedRegex("^#+ (.+)$", RegexOptions.Multiline)]
    private static partial Regex Headings();

    [GeneratedRegex(@"\]\(#([^)]+)\)")]
    private static partial Regex Anchors();

    [GeneratedRegex(@"!\[[^\]]*\]\(([^)]+)\)")]
    private static partial Regex Pictures();

    [GeneratedRegex(@"^(#+(?= )|\||> |\d+\. | *- )|images/[\w.-]+\.png", RegexOptions.Multiline)]
    private static partial Regex Parts();

    [GeneratedRegex(@"\*\*([^*]+)\*\*")]
    private static partial Regex Bold();

    [GeneratedRegex("(?:Content|Text|Header|Hint)=\"([^\"{]+)\"")]
    private static partial Regex SameInBothLanguages();
}
