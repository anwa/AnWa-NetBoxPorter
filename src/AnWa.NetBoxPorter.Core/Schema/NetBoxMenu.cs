namespace AnWa.NetBoxPorter.Core.Schema;

/// <summary>An object type in the navigation menu of the NetBox web interface: menu, group and label in the language of the application.</summary>
public sealed record MenuEntry(string Menu, string Group, string Label, string Type);

/// <summary>
/// The navigation menu of the NetBox web interface, to show object types where users know them from. It covers the
/// core object types of NetBox (<see cref="Entries"/>); a type that is not in the menu is placed in
/// <see cref="OtherMenu"/>, grouped by its app.
/// </summary>
public static partial class NetBoxMenu
{
    /// <summary>Menu for object types that the NetBox menu does not list.</summary>
    public static string OtherMenu => L.T("Other");

    // Built in the static constructor: field initializers of partial class files run in an undefined order.
    private static readonly Dictionary<string, (Item Entry, int Order)> ByType;

    static NetBoxMenu()
    {
        ByType = Entries.Select((e, i) => (e, i)).ToDictionary(x => x.e.English.Type, x => (x.e, x.i), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>All entries in the order of the NetBox menu.</summary>
    public static IReadOnlyList<MenuEntry> All => Entries.Select(e => e.Current).ToList();

    /// <summary>The menu entry of an object type (<c>dcim.device</c>); a type outside the menu goes to <see cref="OtherMenu"/>.</summary>
    public static MenuEntry EntryOf(string type)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (ByType.TryGetValue(type, out (Item Entry, int Order) known))
        {
            return known.Entry.Current;
        }

        int dot = type.IndexOf('.', StringComparison.Ordinal);
        return dot < 0 ? new MenuEntry(OtherMenu, type, type, type) : new MenuEntry(OtherMenu, type[..dot], type[(dot + 1)..], type);
    }

    /// <summary>The object types in the order of the NetBox menu, followed by those outside it by name.</summary>
    public static List<MenuEntry> Arrange(IEnumerable<string> types)
    {
        ArgumentNullException.ThrowIfNull(types);
        return types
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(t => (Entry: EntryOf(t), Order: ByType.TryGetValue(t, out (Item Entry, int Order) known) ? known.Order : int.MaxValue))
            .OrderBy(x => x.Order)
            .ThenBy(x => x.Entry.Group, StringComparer.Ordinal)
            .ThenBy(x => x.Entry.Type, StringComparer.Ordinal)
            .Select(x => x.Entry)
            .ToList();
    }

    /// <summary>A menu entry in both languages.</summary>
    private sealed record Item(MenuEntry German, MenuEntry English)
    {
        public MenuEntry Current => L.Language == L.German ? German : English;
    }

    private static Item Entry(string type, (string Menu, string Group, string Label) german, (string Menu, string Group, string Label) english) =>
        new(new MenuEntry(german.Menu, german.Group, german.Label, type), new MenuEntry(english.Menu, english.Group, english.Label, type));
}
