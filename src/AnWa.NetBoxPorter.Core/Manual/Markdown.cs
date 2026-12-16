using System.Text;

namespace AnWa.NetBoxPorter.Core.Manual;

/// <summary>Kind of a piece of text in a block.</summary>
public enum InlineKind
{
    Text,
    Bold,
    Code,
    Link,
}

/// <summary>A piece of text: plain, bold, code or a link to <see cref="Target"/>.</summary>
public sealed record Inline(InlineKind Kind, string Text, string? Target = null);

/// <summary>A block of a manual page.</summary>
public abstract record Block;

/// <summary>A heading of level 1 to 3.</summary>
public sealed record Heading(int Level, IReadOnlyList<Inline> Text) : Block;

public sealed record Paragraph(IReadOnlyList<Inline> Text) : Block;

/// <summary>A bulleted or numbered list; every item is one paragraph.</summary>
public sealed record ListBlock(bool Ordered, IReadOnlyList<IReadOnlyList<Inline>> Items) : Block;

/// <summary>Preformatted text of a fenced code block.</summary>
public sealed record CodeBlock(string Text) : Block;

/// <summary>A table with a header row.</summary>
public sealed record Table(IReadOnlyList<IReadOnlyList<Inline>> Header, IReadOnlyList<IReadOnlyList<IReadOnlyList<Inline>>> Rows) : Block;

/// <summary>A quoted note.</summary>
public sealed record Note(IReadOnlyList<Inline> Text) : Block;

/// <summary>
/// The small part of Markdown that the manual uses: headings (<c>#</c> to <c>###</c>), paragraphs, bulleted and
/// numbered lists, fenced code blocks, tables, quotes, and in text <c>**bold**</c>, <c>`code`</c> and
/// <c>[text](target)</c>. Everything else is plain text.
/// </summary>
public static class Markdown
{
    public static IReadOnlyList<Block> Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string[] lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var blocks = new List<Block>();
        int i = 0;
        while (i < lines.Length)
        {
            string line = lines[i];
            string trimmed = line.Trim();
            if (trimmed.Length == 0)
            {
                i++;
            }
            else if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                var code = new List<string>();
                i++;
                while (i < lines.Length && !lines[i].Trim().StartsWith("```", StringComparison.Ordinal))
                {
                    code.Add(lines[i]);
                    i++;
                }

                i++;
                blocks.Add(new CodeBlock(string.Join('\n', code)));
            }
            else if (HeadingLevel(trimmed) is > 0 and int level)
            {
                blocks.Add(new Heading(level, Inlines(trimmed[level..].Trim())));
                i++;
            }
            else if (trimmed.StartsWith('|'))
            {
                var rows = new List<IReadOnlyList<IReadOnlyList<Inline>>>();
                while (i < lines.Length && lines[i].Trim().StartsWith('|'))
                {
                    string row = lines[i].Trim();
                    if (!IsSeparatorRow(row))
                    {
                        rows.Add(Cells(row));
                    }

                    i++;
                }

                blocks.Add(new Table(rows[0], rows.Skip(1).ToList()));
            }
            else if (trimmed.StartsWith('>'))
            {
                var note = new List<string>();
                while (i < lines.Length && lines[i].Trim().StartsWith('>'))
                {
                    note.Add(lines[i].Trim()[1..].Trim());
                    i++;
                }

                blocks.Add(new Note(Inlines(string.Join(' ', note))));
            }
            else if (ListItem(trimmed) is { } first)
            {
                var items = new List<IReadOnlyList<Inline>>();
                var current = new StringBuilder(first.Text);
                i++;
                while (i < lines.Length && lines[i].Trim().Length > 0)
                {
                    string next = lines[i].Trim();
                    if (ListItem(next) is { } item)
                    {
                        items.Add(Inlines(current.ToString()));
                        current.Clear().Append(item.Text);
                    }
                    else
                    {
                        current.Append(' ').Append(next);
                    }

                    i++;
                }

                items.Add(Inlines(current.ToString()));
                blocks.Add(new ListBlock(first.Ordered, items));
            }
            else
            {
                var paragraph = new List<string>();
                while (i < lines.Length && lines[i].Trim() is { Length: > 0 } next && !StartsBlock(next))
                {
                    paragraph.Add(next);
                    i++;
                }

                blocks.Add(new Paragraph(Inlines(string.Join(' ', paragraph))));
            }
        }

        return blocks;
    }

    /// <summary>The text of inline Markdown: bold, code and links as found in <paramref name="text"/>.</summary>
    public static IReadOnlyList<Inline> Inlines(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var inlines = new List<Inline>();
        var plain = new StringBuilder();
        int i = 0;
        while (i < text.Length)
        {
            if (text[i] == '`' && text.IndexOf('`', i + 1) is > 0 and int codeEnd)
            {
                Flush();
                inlines.Add(new Inline(InlineKind.Code, text[(i + 1)..codeEnd]));
                i = codeEnd + 1;
            }
            else if (text.AsSpan(i).StartsWith("**") && text.IndexOf("**", i + 2, StringComparison.Ordinal) is > 0 and int boldEnd)
            {
                Flush();
                inlines.Add(new Inline(InlineKind.Bold, text[(i + 2)..boldEnd]));
                i = boldEnd + 2;
            }
            else if (text[i] == '[' && text.IndexOf("](", i, StringComparison.Ordinal) is > 0 and int middle
                && text.IndexOf(')', middle) is > 0 and int linkEnd && text.IndexOf(']', i) == middle)
            {
                Flush();
                inlines.Add(new Inline(InlineKind.Link, text[(i + 1)..middle], text[(middle + 2)..linkEnd]));
                i = linkEnd + 1;
            }
            else
            {
                plain.Append(text[i]);
                i++;
            }
        }

        Flush();
        return inlines;

        void Flush()
        {
            if (plain.Length > 0)
            {
                inlines.Add(new Inline(InlineKind.Text, plain.ToString()));
                plain.Clear();
            }
        }
    }

    /// <summary>The visible text of inline Markdown, for search and titles.</summary>
    public static string PlainText(IEnumerable<Inline> inlines) => string.Concat(inlines.Select(i => i.Text));

    private static int HeadingLevel(string line)
    {
        int level = 0;
        while (level < line.Length && line[level] == '#')
        {
            level++;
        }

        return level is >= 1 and <= 3 && line.Length > level && line[level] == ' ' ? level : 0;
    }

    private static (bool Ordered, string Text)? ListItem(string line)
    {
        if (line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal))
        {
            return (false, line[2..].Trim());
        }

        int digits = 0;
        while (digits < line.Length && char.IsAsciiDigit(line[digits]))
        {
            digits++;
        }

        return digits > 0 && line.Length > digits + 1 && line[digits] == '.' && line[digits + 1] == ' '
            ? (true, line[(digits + 2)..].Trim())
            : null;
    }

    private static bool StartsBlock(string line) =>
        line.StartsWith("```", StringComparison.Ordinal) || HeadingLevel(line) > 0 || line.StartsWith('|') || line.StartsWith('>') || ListItem(line) is not null;

    private static bool IsSeparatorRow(string row) => row.All(c => c is '|' or '-' or ':' or ' ');

    private static List<IReadOnlyList<Inline>> Cells(string row)
    {
        string inner = row.Trim('|');
        return inner.Split('|').Select(cell => Inlines(cell.Trim())).ToList();
    }
}
