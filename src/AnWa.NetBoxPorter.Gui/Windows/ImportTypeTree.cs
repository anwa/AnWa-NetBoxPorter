using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;

using AnWa.NetBoxPorter.Core.Import;

namespace AnWa.NetBoxPorter.Gui.Windows;

/// <summary>A checkable node of the import tree: an app with the object types of the loaded files, or one type.</summary>
public sealed class ImportTypeNode : INotifyPropertyChanged
{
    private bool? _isChecked = true;
    private bool _isExpanded = true;

    private ImportTypeNode(string label, string detail, string? type)
    {
        Label = label;
        Detail = detail;
        Type = type;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The user checked or unchecked a node.</summary>
    internal Action? Changed { get; set; }

    public string Label { get; }

    public string Detail { get; }

    /// <summary>The object type (<c>dcim.site</c>) of a type node; null for an app node.</summary>
    public string? Type { get; }

    public ImportTypeNode? Parent { get; private set; }

    public ObservableCollection<ImportTypeNode> Children { get; } = [];

    public bool IsExpanded
    {
        get => _isExpanded;
        set => Set(ref _isExpanded, value);
    }

    /// <summary>Checked, unchecked or (for an app) partly checked; checking an app checks all its types.</summary>
    public bool? IsChecked
    {
        get => _isChecked;
        set
        {
            bool target = value ?? false;
            if (Children.Count > 0)
            {
                foreach (ImportTypeNode child in Children)
                {
                    child.Set(ref child._isChecked, target, nameof(IsChecked));
                }

                UpdateFromChildren();
            }
            else
            {
                Set(ref _isChecked, target);
                Parent?.UpdateFromChildren();
            }

            (Parent ?? this).Changed?.Invoke();
        }
    }

    /// <summary>One node per app with its object types and their object counts, all checked.</summary>
    public static ObservableCollection<ImportTypeNode> Build(ImportSet set, Action changed)
    {
        ArgumentNullException.ThrowIfNull(set);
        var apps = new ObservableCollection<ImportTypeNode>();
        foreach (IGrouping<string, KeyValuePair<string, List<System.Text.Json.Nodes.JsonObject>>> group in set.Objects.GroupBy(o => App(o.Key)))
        {
            int total = group.Sum(g => g.Value.Count);
            var app = new ImportTypeNode(group.Key, Objects(total), null) { Changed = changed };
            foreach ((string type, List<System.Text.Json.Nodes.JsonObject> objects) in group)
            {
                string name = type.Contains('.', StringComparison.Ordinal) ? type[(type.IndexOf('.', StringComparison.Ordinal) + 1)..] : type;
                app.Children.Add(new ImportTypeNode(name, Objects(objects.Count), type) { Parent = app });
            }

            apps.Add(app);
        }

        return apps;
    }

    /// <summary>The object types of the checked type nodes.</summary>
    public static List<string> Checked(IEnumerable<ImportTypeNode> apps) =>
        apps.SelectMany(a => a.Children).Where(c => c.IsChecked == true).Select(c => c.Type!).ToList();

    /// <summary>Checks or unchecks every node, without reporting each one.</summary>
    public static void SetAll(IEnumerable<ImportTypeNode> apps, bool value)
    {
        foreach (ImportTypeNode app in apps)
        {
            foreach (ImportTypeNode child in app.Children)
            {
                child.Set(ref child._isChecked, value, nameof(IsChecked));
            }

            app.UpdateFromChildren();
        }
    }

    private static string App(string type) => type.Contains('.', StringComparison.Ordinal) ? type[..type.IndexOf('.', StringComparison.Ordinal)] : type;

    private static string Objects(int count) => count == 1 ? "1 Objekt" : $"{count.ToString("N0", CultureInfo.CurrentCulture)} Objekte";

    private void UpdateFromChildren()
    {
        bool? state = Children.All(c => c.IsChecked == true) ? true
            : Children.All(c => c.IsChecked == false) ? false
            : null;
        Set(ref _isChecked, state, nameof(IsChecked));
    }

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (!EqualityComparer<T>.Default.Equals(field, value))
        {
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}
