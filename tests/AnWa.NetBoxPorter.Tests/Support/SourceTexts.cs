using System.Text;
using System.Text.RegularExpressions;

namespace AnWa.NetBoxPorter.Tests.Support;

/// <summary>Finds the texts of the applications in their source files.</summary>
internal static partial class SourceTexts
{
    /// <summary>The source files of the applications, without generated ones.</summary>
    public static IEnumerable<string> Files() => Directory
        .EnumerateFiles(Path.Combine(Repository.Root(), "src"), "*.*", SearchOption.AllDirectories)
        .Where(f => Path.GetExtension(f) is ".cs" or ".xaml" && !f.Split(Path.DirectorySeparatorChar).Any(p => p is "obj" or "bin"));

    /// <summary>The keys of all texts in a file: <c>L.T("…")</c>, <c>L.F($"…")</c>, <c>L.I($"…")</c> and <c>{w:Text '…'}</c>.</summary>
    public static IEnumerable<string> Keys(string source)
    {
        foreach (Match match in Plain().Matches(source))
        {
            yield return Regex.Unescape(match.Groups[1].Value);
        }

        foreach (Match match in Xaml().Matches(source))
        {
            yield return match.Groups[1].Value;
        }

        foreach (Match match in Interpolated().Matches(source))
        {
            yield return Template(source, match.Index + match.Length);
        }
    }

    /// <summary>The template of an interpolated string that starts at <paramref name="i"/>: numbered placeholders with their format.</summary>
    private static string Template(string source, int i)
    {
        var template = new StringBuilder();
        int number = 0;
        for (; source[i] != '"'; i++)
        {
            if (source[i] != '{')
            {
                template.Append(source[i] == '\\' ? source[++i] : source[i]);
                continue;
            }

            int nesting = 0;
            int format = -1;
            bool quoted = false;
            int start = i;
            for (i++; quoted || nesting > 0 || source[i] != '}'; i++)
            {
                char c = source[i];
                if (c == '"')
                {
                    quoted = !quoted;
                }
                else if (!quoted)
                {
                    nesting += c is '(' or '[' or '{' ? 1 : c is ')' or ']' or '}' ? -1 : 0;
                    format = c == ':' && nesting == 0 && format < 0 ? i : format;
                }
            }

            Assert.True(i > start);
            template.Append('{').Append(number++).Append(format < 0 ? string.Empty : source[format..i]).Append('}');
        }

        return template.ToString();
    }

    [GeneratedRegex("""\bL\.T\(\s*"((?:[^"\\]|\\.)*)"\)""")]
    private static partial Regex Plain();

    [GeneratedRegex("""\bL\.[FI]\(\s*\$" """, RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex Interpolated();

    [GeneratedRegex(@"\{w:Text '([^']*)'\}")]
    private static partial Regex Xaml();
}
