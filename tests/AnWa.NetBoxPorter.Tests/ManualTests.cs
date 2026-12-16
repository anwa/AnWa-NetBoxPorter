using AnWa.NetBoxPorter.Core.Manual;

namespace AnWa.NetBoxPorter.Tests;

public sealed class ManualTests
{
    [Fact]
    public void ParsesTheBlocksTheManualUses()
    {
        IReadOnlyList<Block> blocks = Markdown.Parse("""
            # Titel

            Ein Absatz
            über zwei Zeilen mit **fett**, `code` und [Link](02-b.md#teil).

            - eins
              weiter
            - zwei

            1. erst
            2. dann

            | A | B |
            |---|---|
            | x | `y` |

            > Hinweis

            ```text
            netbox-porter --help
              eingerückt
            ```

            ## Unterpunkt
            """);

        Assert.Collection(blocks,
            b => Assert.Equal(new Heading(1, [new Inline(InlineKind.Text, "Titel")]).Level, Assert.IsType<Heading>(b).Level),
            b =>
            {
                Paragraph p = Assert.IsType<Paragraph>(b);
                Assert.Equal("Ein Absatz über zwei Zeilen mit fett, code und Link.", Markdown.PlainText(p.Text));
                Assert.Contains(new Inline(InlineKind.Bold, "fett"), p.Text);
                Assert.Contains(new Inline(InlineKind.Code, "code"), p.Text);
                Assert.Contains(new Inline(InlineKind.Link, "Link", "02-b.md#teil"), p.Text);
            },
            b =>
            {
                ListBlock l = Assert.IsType<ListBlock>(b);
                Assert.False(l.Ordered);
                Assert.Equal(["eins weiter", "zwei"], l.Items.Select(Markdown.PlainText));
            },
            b => Assert.True(Assert.IsType<ListBlock>(b).Ordered),
            b =>
            {
                Table t = Assert.IsType<Table>(b);
                Assert.Equal(["A", "B"], t.Header.Select(Markdown.PlainText));
                Assert.Equal(InlineKind.Code, Assert.Single(t.Rows)[1][0].Kind);
            },
            b => Assert.Equal("Hinweis", Markdown.PlainText(Assert.IsType<Note>(b).Text)),
            b => Assert.Equal("netbox-porter --help\n  eingerückt", Assert.IsType<CodeBlock>(b).Text),
            b => Assert.Equal(2, Assert.IsType<Heading>(b).Level));
    }

    [Fact]
    public void UnclosedMarksStayText()
    {
        Assert.Equal([new Inline(InlineKind.Text, "a ** b ` c [d]")], Markdown.Inlines("a ** b ` c [d]"));
    }

    [Fact]
    public void TheBookOrdersPagesFindsLinksAndSearches()
    {
        var book = new ManualBook([("02-b.md", "# Zweite\n\nImport mit **Plan**."), ("01-a.md", "# Erste\n\nText")]);

        Assert.Equal(["Erste", "Zweite"], book.Pages.Select(p => p.Title));
        Assert.Equal("Zweite", book.Find("./02-B.md#plan")?.Title);
        Assert.Null(book.Find("03-c.md"));
        ManualHit hit = Assert.Single(book.Search("plan"));
        Assert.Equal("Import mit Plan.", hit.Snippet);
        Assert.Empty(book.Search("  "));
    }

    [Fact]
    public void EveryLinkOfTheManualPointsToAPage()
    {
        string folder = Path.Combine(RepositoryRoot(), "src", "AnWa.NetBoxPorter.Gui", "Manual");
        var book = new ManualBook(Directory.GetFiles(folder, "*.md").Select(f => (Path.GetFileName(f), File.ReadAllText(f))));

        Assert.True(book.Pages.Count >= 6);
        Assert.Equal("Überblick", book.Pages[0].Title);
        foreach (ManualPage page in book.Pages)
        {
            Assert.IsType<Heading>(page.Blocks[0]);
            foreach (Inline link in Links(page.Blocks).Where(l => !l.Target!.StartsWith("http", StringComparison.Ordinal)))
            {
                Assert.True(book.Find(link.Target!) is not null, $"{page.Name}: {link.Target}");
            }
        }
    }

    private static IEnumerable<Inline> Links(IEnumerable<Block> blocks) => blocks.SelectMany(b => b switch
    {
        Paragraph p => p.Text,
        Note n => n.Text,
        Heading h => h.Text,
        ListBlock l => l.Items.SelectMany(i => i),
        Table t => t.Rows.Prepend(t.Header).SelectMany(r => r.SelectMany(c => c)),
        _ => [],
    }).Where(i => i.Kind == InlineKind.Link);

    private static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AnWa.NetBoxPorter.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
