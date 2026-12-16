namespace AnWa.NetBoxPorter.Core.Manual;

/// <summary>A page of the manual: its file name, the title from its first heading and its blocks.</summary>
public sealed record ManualPage(string Name, string Title, IReadOnlyList<Block> Blocks, string SearchText);

/// <summary>A page that contains the search text, with the line it was found in.</summary>
public sealed record ManualHit(ManualPage Page, string Snippet);

/// <summary>The pages of the manual in file name order; links between pages use the file name.</summary>
public sealed class ManualBook
{
    private readonly Dictionary<string, ManualPage> _byName;

    public ManualBook(IEnumerable<(string Name, string Text)> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        Pages = files
            .OrderBy(f => f.Name, StringComparer.Ordinal)
            .Select(f => Page(f.Name, f.Text))
            .ToList();
        _byName = Pages.ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyList<ManualPage> Pages { get; }

    /// <summary>The page a link points to; the part after <c>#</c> and a leading <c>./</c> are ignored.</summary>
    public ManualPage? Find(string target)
    {
        ArgumentNullException.ThrowIfNull(target);
        string name = target.Split('#')[0];
        if (name.StartsWith("./", StringComparison.Ordinal))
        {
            name = name[2..];
        }

        return _byName.GetValueOrDefault(name);
    }

    /// <summary>Pages whose text contains <paramref name="query"/> (case ignored), with the first line it is found in.</summary>
    public IReadOnlyList<ManualHit> Search(string query)
    {
        ArgumentNullException.ThrowIfNull(query);
        string q = query.Trim();
        if (q.Length == 0)
        {
            return [];
        }

        var hits = new List<ManualHit>();
        foreach (ManualPage page in Pages)
        {
            string? line = page.SearchText.Split('\n').FirstOrDefault(l => l.Contains(q, StringComparison.CurrentCultureIgnoreCase));
            if (line is not null)
            {
                hits.Add(new ManualHit(page, line.Length > 140 ? line[..140] + " …" : line));
            }
        }

        return hits;
    }

    private static ManualPage Page(string name, string text)
    {
        IReadOnlyList<Block> blocks = Markdown.Parse(text);
        string title = blocks.OfType<Heading>().FirstOrDefault() is { } heading ? Markdown.PlainText(heading.Text) : name;
        var search = new List<string>();
        foreach (Block block in blocks)
        {
            switch (block)
            {
                case Heading h:
                    search.Add(Markdown.PlainText(h.Text));
                    break;
                case Paragraph p:
                    search.Add(Markdown.PlainText(p.Text));
                    break;
                case Note n:
                    search.Add(Markdown.PlainText(n.Text));
                    break;
                case ListBlock l:
                    search.AddRange(l.Items.Select(Markdown.PlainText));
                    break;
                case CodeBlock c:
                    search.AddRange(c.Text.Split('\n'));
                    break;
                case Table t:
                    search.AddRange(t.Rows.Prepend(t.Header).Select(r => string.Join(" | ", r.Select(Markdown.PlainText))));
                    break;
            }
        }

        return new ManualPage(name, title, blocks, string.Join('\n', search));
    }
}
