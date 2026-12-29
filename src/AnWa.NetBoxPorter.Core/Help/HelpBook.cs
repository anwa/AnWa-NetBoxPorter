using System.Text.RegularExpressions;

namespace AnWa.NetBoxPorter.Core.Help;

public enum HelpBlockKind
{
    Paragraph,
    Item,
    Quote,
    Code,
    Table,
    Picture,
}

/// <param name="Text">Text with the marks for bold, code and links; the file name of a picture.</param>
/// <param name="Marker">Bullet or number of an item.</param>
/// <param name="Level">Depth of an item, from 0.</param>
/// <param name="Rows">Cells of a table; the first row is its heading.</param>
public sealed record HelpBlock(HelpBlockKind Kind, string Text, string Marker = "", int Level = 0, IReadOnlyList<IReadOnlyList<string>>? Rows = null);

/// <summary>A chapter or section of the manual, shown as a page of its own.</summary>
/// <param name="Id">The anchor that GitHub gives the heading.</param>
/// <param name="Level">1 for a chapter, 2 for a section of it.</param>
public sealed record HelpTopic(string Id, string Title, int Level, IReadOnlyList<HelpBlock> Blocks)
{
    public override string ToString() => Title;
}

public enum HelpStyle
{
    Normal,
    Bold,
    Code,
    Link,
}

/// <summary>A piece of text in one style; <c>Target</c> is the address of a link.</summary>
public sealed record HelpInline(string Text, HelpStyle Style = HelpStyle.Normal, string Target = "");

/// <summary>The manual, read from the Markdown file that GitHub shows, too. It knows the elements that the manual uses.</summary>
public sealed partial class HelpBook(IReadOnlyList<HelpTopic> topics)
{
    private const string Folder = "manual/";

    /// <summary>The list of links at the start; the window has its own list of topics.</summary>
    private static readonly string[] s_contents = ["Inhalt", "Contents"];

    private static readonly Lazy<HelpBook> s_german = new(() => Read(L.German));
    private static readonly Lazy<HelpBook> s_english = new(() => Read(L.English));

    /// <summary>The manual in the language of the application.</summary>
    public static HelpBook Default => For(L.Language);

    public static HelpBook For(string language) => language == L.English ? s_english.Value : s_german.Value;

    public IReadOnlyList<HelpTopic> Topics { get; } = topics;

    /// <summary>A file of the manual that is part of the program, or null.</summary>
    public static Stream? OpenFile(string name) => typeof(HelpBook).Assembly.GetManifestResourceStream(Folder + name);

    public HelpTopic? Find(string id) => Topics.FirstOrDefault(t => t.Id == id);

    /// <summary>
    /// The topic that the program names. It uses the anchors of the German manual; the English one has the same structure,
    /// so the topic stands at the same place.
    /// </summary>
    public HelpTopic? FindNamed(string germanId)
    {
        int index = s_german.Value.Topics.ToList().FindIndex(t => t.Id == germanId);
        return index >= 0 && index < Topics.Count ? Topics[index] : null;
    }

    public static string[] Words(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>Topics that contain all words; topics with a word in the title come first.</summary>
    public IReadOnlyList<HelpTopic> Search(string text)
    {
        string[] words = Words(text);
        return [.. Topics.Where(t => words.All($"{t.Title}\n{PlainText(t)}".ContainsIgnoreCase)).OrderByDescending(t => words.Any(t.Title.ContainsIgnoreCase))];
    }

    /// <summary>Splits a text into parts that are one of the words and parts that are not.</summary>
    public static IEnumerable<(string Text, bool IsHit)> Mark(string text, IReadOnlyCollection<string> words)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(words);
        if (words.Count == 0)
        {
            return [(text, false)];
        }

        string pattern = $"({string.Join('|', words.OrderByDescending(w => w.Length).Select(Regex.Escape))})";
        return Regex.Split(text, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Select((part, i) => (part, i % 2 == 1)).Where(p => p.part.Length > 0);
    }

    public static IEnumerable<HelpInline> Inlines(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        int start = 0;
        foreach (Match match in Marks().Matches(text))
        {
            if (match.Index > start)
            {
                yield return new HelpInline(text[start..match.Index]);
            }

            start = match.Index + match.Length;
            yield return match.Groups["bold"] is { Success: true } bold ? new HelpInline(bold.Value, HelpStyle.Bold)
                : match.Groups["code"] is { Success: true } code ? new HelpInline(code.Value, HelpStyle.Code)
                : new HelpInline(match.Groups["link"].Value, HelpStyle.Link, match.Groups["target"].Value);
        }

        if (start < text.Length)
        {
            yield return new HelpInline(text[start..]);
        }
    }

    /// <summary>The anchor that GitHub gives a heading.</summary>
    public static string Anchor(string heading)
    {
        ArgumentNullException.ThrowIfNull(heading);
        return NotInAnchor().Replace(heading.ToLowerInvariant(), string.Empty).Replace(' ', '-');
    }

    public static HelpBook Parse(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        List<HelpTopic> topics = [];
        List<HelpBlock> blocks = [];
        List<string>? code = null;
        List<IReadOnlyList<string>>? rows = null;
        foreach (string line in markdown.ReplaceLineEndings("\n").Split('\n'))
        {
            if (line.StartsWith("```", StringComparison.Ordinal))
            {
                if (code is not null)
                {
                    blocks.Add(new HelpBlock(HelpBlockKind.Code, string.Join('\n', code)));
                }

                code = code is null ? [] : null;
                continue;
            }

            if (code is not null)
            {
                code.Add(line);
                continue;
            }

            if (line.StartsWith('|'))
            {
                if (rows is null)
                {
                    rows = [];
                    blocks.Add(new HelpBlock(HelpBlockKind.Table, string.Empty, Rows: rows));
                }

                if (!TableRule().IsMatch(line))
                {
                    rows.Add([.. line.Trim('|', ' ').Split('|').Select(c => c.Trim())]);
                }

                continue;
            }

            rows = null;
            if (Heading().Match(line) is { Success: true } heading)
            {
                string title = heading.Groups["title"].Value;
                blocks = [];
                topics.Add(new HelpTopic(Anchor(title), title, Math.Max(1, heading.Groups["level"].Length - 1), blocks));
            }
            else if (Picture().Match(line) is { Success: true } picture)
            {
                blocks.Add(new HelpBlock(HelpBlockKind.Picture, picture.Groups["file"].Value, picture.Groups["name"].Value));
            }
            else if (Item().Match(line) is { Success: true } item)
            {
                string marker = item.Groups["marker"].Value;
                blocks.Add(new HelpBlock(HelpBlockKind.Item, item.Groups["text"].Value, marker == "-" ? "•" : marker, item.Groups["indent"].Length > 0 ? 1 : 0));
            }
            else if (line.StartsWith("> ", StringComparison.Ordinal))
            {
                blocks.Add(new HelpBlock(HelpBlockKind.Quote, line[2..]));
            }
            else if (line.Trim() is { Length: > 0 } text)
            {
                blocks.Add(new HelpBlock(HelpBlockKind.Paragraph, text));
            }
        }

        return new HelpBook([.. topics.Where(t => !s_contents.Contains(t.Title))]);
    }

    private static HelpBook Read(string language)
    {
        using var reader = new StreamReader(OpenFile($"manual.{language}.md")!);
        return Parse(reader.ReadToEnd());
    }

    private static string PlainText(HelpTopic topic) => string.Join('\n', topic.Blocks.Where(b => b.Kind != HelpBlockKind.Picture)
        .SelectMany(b => b.Rows is null ? [b.Text] : b.Rows.SelectMany(r => r)).Select(t => string.Concat(Inlines(t).Select(i => i.Text))));

    [GeneratedRegex(@"^(?<level>#{1,3}) (?<title>.+)$")]
    private static partial Regex Heading();

    [GeneratedRegex(@"^!\[(?<name>[^\]]*)\]\((?<file>[^)]+)\)$")]
    private static partial Regex Picture();

    [GeneratedRegex(@"^(?<indent> *)(?<marker>-|\d+\.) (?<text>.+)$")]
    private static partial Regex Item();

    [GeneratedRegex(@"^[|\-: ]+$")]
    private static partial Regex TableRule();

    [GeneratedRegex(@"\*\*(?<bold>[^*]+)\*\*|`(?<code>[^`]+)`|\[(?<link>[^\]]+)\]\((?<target>[^)]+)\)")]
    private static partial Regex Marks();

    [GeneratedRegex(@"[^\w\- ]")]
    private static partial Regex NotInAnchor();
}

file static class TextExtensions
{
    public static bool ContainsIgnoreCase(this string text, string word) => text.Contains(word, StringComparison.InvariantCultureIgnoreCase);
}
