using System.Text.RegularExpressions;

using AnWa.NetBoxPorter.Core.Help;
using AnWa.NetBoxPorter.Core.Localization;
using AnWa.NetBoxPorter.Tests.Support;

namespace AnWa.NetBoxPorter.Tests;

public partial class HelpBookTests
{
    /// <summary>The program names topics by the anchors of the German manual; both languages have them at the same place.</summary>
    [Fact]
    public void EveryTopicOfTheApplicationExists()
    {
        string[] used = [.. SourceTexts.Files().SelectMany(f => UsedTopics().Matches(File.ReadAllText(f))).Select(m => m.Groups[1].Value).Distinct()];

        Assert.Contains("der-ablauf", used);
        Assert.Contains("plan-übernehmen", used);
        Assert.All(used, id =>
        {
            Assert.Same(HelpBook.For(L.German).Find(id), HelpBook.For(L.German).FindNamed(id));
            Assert.NotNull(HelpBook.For(L.German).Find(id));
            Assert.NotNull(HelpBook.For(L.English).FindNamed(id));
        });
        Assert.Equal("Apply the plan", HelpBook.For(L.English).FindNamed("plan-übernehmen")!.Title);
        Assert.Null(HelpBook.For(L.English).FindNamed("gibt-es-nicht"));
    }

    /// <summary>What the reader does not know would be shown with its marks.</summary>
    [Theory]
    [InlineData(L.German)]
    [InlineData(L.English)]
    public void TheReaderKnowsEverythingInTheManual(string language)
    {
        HelpBook book = HelpBook.For(language);
        Assert.Equal(book.Topics.Count, book.Topics.Select(t => t.Id).Distinct().Count());
        Assert.All(book.Topics, t => Assert.NotEmpty(t.Blocks));

        HelpBlock[] blocks = [.. book.Topics.SelectMany(t => t.Blocks)];
        Assert.All(blocks.Where(b => b.Kind == HelpBlockKind.Picture), b =>
        {
            using Stream? file = HelpBook.OpenFile(b.Text);
            Assert.NotNull(file);
        });
        Assert.All(blocks.Where(b => b.Rows is not null), b => Assert.Single(b.Rows!.Select(r => r.Count).Distinct()));

        HelpInline[] inlines = [.. blocks.Where(b => b.Kind is not (HelpBlockKind.Code or HelpBlockKind.Picture))
            .SelectMany(b => b.Rows is null ? [b.Text] : b.Rows.SelectMany(r => r)).SelectMany(HelpBook.Inlines)];
        Assert.All(inlines.Where(i => i.Style != HelpStyle.Code), i => Assert.DoesNotMatch(@"\*\*|`|\]\(|^#|^\||^>|^- |!\[", i.Text));
        Assert.All(inlines.Where(i => i.Style == HelpStyle.Link), i =>
            Assert.True(i.Target.StartsWith("https://", StringComparison.Ordinal) || book.Find(i.Target[1..]) is not null, i.Target));
    }

    [Fact]
    public void ReadsTheElements()
    {
        HelpBook book = HelpBook.Parse("# Titel\r\n\r\nText\r\n\r\n## Contents\n\n- [A b](#a-b)\n\n## A b: „C“\n\n1. Eins\n   - Unter **fett**\n\n> Hinweis\n\n| X | Y |\n|---|---|\n| 1 | 2 |\n\n### D\n\n```text\n# kein Titel\n\n- x\n```\n![Bild](images/x.png)\n");

        Assert.Equal(["titel", "a-b-c", "d"], book.Topics.Select(t => t.Id));
        Assert.Equal([1, 1, 2], book.Topics.Select(t => t.Level));
        IReadOnlyList<HelpBlock> blocks = book.Topics[1].Blocks;
        Assert.Equal([HelpBlockKind.Item, HelpBlockKind.Item, HelpBlockKind.Quote, HelpBlockKind.Table], blocks.Select(b => b.Kind));
        Assert.Equal([("1.", 0), ("•", 1)], blocks.Take(2).Select(b => (b.Marker, b.Level)));
        Assert.Equal([["X", "Y"], ["1", "2"]], blocks[3].Rows!);
        Assert.Equal([new HelpBlock(HelpBlockKind.Code, "# kein Titel\n\n- x"), new HelpBlock(HelpBlockKind.Picture, "images/x.png", "Bild")], book.Topics[2].Blocks);
        Assert.Equal([new("a "), new("b", HelpStyle.Bold), new(" "), new("c", HelpStyle.Code), new("d", HelpStyle.Link, "#e")], HelpBook.Inlines("a **b** `c`[d](#e)"));
    }

    [Fact]
    public void SearchFindsAllWordsAndTheTitleFirst()
    {
        HelpBook book = HelpBook.For(L.German);
        Assert.Equal("exitcodes", book.Search("EXITCODES")[0].Id);
        Assert.Contains(book.Search("dpapi umgebungsvariable"), t => t.Id == "daten-und-einstellungen");
        Assert.Empty(book.Search("filter gibtesnicht"));
        Assert.Equal(book.Topics.Count, book.Search(" ").Count);
        Assert.Equal("dependencies", HelpBook.For(L.English).Search("dependencies")[0].Id);
        Assert.Equal([("Der ", false), ("Ordner", true), (" (x)", false)], HelpBook.Mark("Der Ordner (x)", ["ordner"]));
        Assert.Equal([("a ", false), ("(x)", true)], HelpBook.Mark("a (x)", ["(X)"]));
        Assert.Equal([("a", false)], HelpBook.Mark("a", []));
    }

    [GeneratedRegex("(?:HelpContext\\.Topic=|SetTopic\\(\\w+, |FirstTopic = )\"([^\"]+)\"")]
    private static partial Regex UsedTopics();
}
