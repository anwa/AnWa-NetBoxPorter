using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace AnWa.NetBoxPorter.Core.Localization;

/// <summary>
/// Texts in the language of the application. English is the source language: every text in the code is English and is
/// looked up in the German table <c>Localization/de.json</c> (English text → German text) when the language is German,
/// the default. Interpolated texts are looked up by their template, for example <c>L.F($"{count:N0} objects")</c> by
/// <c>"{0:N0} objects"</c>, and formatted with the current culture.
/// </summary>
public static class L
{
    public const string German = "de";
    public const string English = "en";

    private static readonly Lazy<IReadOnlyDictionary<string, string>> Table = new(LoadGerman);

    /// <summary>Language of the texts: <see cref="German"/> or <see cref="English"/>.</summary>
    public static string Language { get; private set; } = German;

    /// <summary>The German table, for tests.</summary>
    internal static IReadOnlyDictionary<string, string> GermanTexts => Table.Value;

    /// <summary>Culture of numbers and dates for a language: de-DE or en-GB.</summary>
    public static CultureInfo CultureFor(string language) => CultureInfo.GetCultureInfo(language == English ? "en-GB" : "de-DE");

    /// <summary>The supported language for a saved or typed value; everything unknown is German.</summary>
    public static string Normalize(string? language) =>
        string.Equals(language?.Trim(), English, StringComparison.OrdinalIgnoreCase) ? English : German;

    /// <summary>Sets the language of the texts and the culture of numbers and dates for the whole process.</summary>
    public static void SetLanguage(string? language)
    {
        Language = Normalize(language);
        CultureInfo culture = CultureFor(Language);
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
    }

    /// <summary>The text in the current language; a text without translation stays English.</summary>
    public static string T(string english)
    {
        ArgumentNullException.ThrowIfNull(english);
        return Language == German && Table.Value.TryGetValue(english, out string? german) ? german : english;
    }

    /// <summary>An interpolated text in the current language, formatted with the current culture.</summary>
    public static string F(FormattableString english) => I(english).ToString(CultureInfo.CurrentCulture);

    /// <summary>Like <see cref="F"/>, but not formatted yet, for consumers that escape the values themselves.</summary>
    public static FormattableString I(FormattableString english)
    {
        ArgumentNullException.ThrowIfNull(english);
        return FormattableStringFactory.Create(T(english.Format), english.GetArguments());
    }

    /// <summary>The text in the quotation marks of the current language.</summary>
    public static string Quote(string text) => Language == German ? $"„{text}“" : $"“{text}”";

    private static Dictionary<string, string> LoadGerman()
    {
        using Stream stream = typeof(L).Assembly.GetManifestResourceStream("Localization/de.json")
            ?? throw new InvalidOperationException("The German texts are missing in the assembly.");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? [];
    }
}
