using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

using AnWa.NetBoxPorter.Core.Schema;

namespace AnWa.NetBoxPorter.Gui.Windows;

/// <summary>A checkable node of the endpoint tree: an app with its endpoints, or one endpoint.</summary>
public sealed class EndpointNode : INotifyPropertyChanged
{
    private bool? _isChecked = false;
    private bool _isExpanded;

    private EndpointNode(string label, string detail, ObjectTypeInfo? type)
    {
        Label = label;
        Detail = detail;
        Type = type;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Label { get; }

    public string Detail { get; }

    /// <summary>The object type of an endpoint node; null for an app node.</summary>
    public ObjectTypeInfo? Type { get; }

    public EndpointNode? Parent { get; private set; }

    public ObservableCollection<EndpointNode> Children { get; } = [];

    public bool IsExpanded
    {
        get => _isExpanded;
        set => Set(ref _isExpanded, value);
    }

    /// <summary>Checked, unchecked or (for an app) partly checked. Checking an app checks the endpoints that belong to the app selection.</summary>
    public bool? IsChecked
    {
        get => _isChecked;
        set
        {
            bool target = value ?? false;
            if (Children.Count > 0)
            {
                foreach (EndpointNode child in Children)
                {
                    child.SetChecked(target && child.Type!.InAppSelection, updateParent: false);
                }

                UpdateFromChildren();
            }
            else
            {
                SetChecked(target, updateParent: true);
            }
        }
    }

    /// <summary>Builds the tree: one node per app with its endpoints.</summary>
    public static ObservableCollection<EndpointNode> Build(SchemaCatalog catalog)
    {
        var apps = new ObservableCollection<EndpointNode>();
        foreach (IGrouping<string, ObjectTypeInfo> group in catalog.Types.GroupBy(t => t.App))
        {
            var app = new EndpointNode(group.Key, group.Count() == 1 ? "1 Endpunkt" : $"{group.Count()} Endpunkte", null);
            foreach (ObjectTypeInfo type in group)
            {
                string detail = type.InAppSelection ? type.Name : $"{type.Name} – nur einzeln wählbar";
                app.Children.Add(new EndpointNode(type.Endpoint[(type.App.Length + 1)..], detail, type) { Parent = app });
            }

            apps.Add(app);
        }

        return apps;
    }

    /// <summary>The checked endpoints of the tree.</summary>
    public static List<ObjectTypeInfo> Checked(IEnumerable<EndpointNode> apps) =>
        apps.SelectMany(a => a.Children).Where(c => c.IsChecked == true).Select(c => c.Type!).ToList();

    /// <summary>
    /// The selection as the user would type it: an app when all endpoints of its app selection are checked, otherwise
    /// the single endpoints.
    /// </summary>
    public static List<string> Selectors(IEnumerable<EndpointNode> apps)
    {
        var selectors = new List<string>();
        foreach (EndpointNode app in apps)
        {
            List<EndpointNode> inApp = app.Children.Where(c => c.Type!.InAppSelection).ToList();
            bool whole = inApp.Count > 0 && inApp.All(c => c.IsChecked == true);
            if (whole)
            {
                selectors.Add(app.Label);
            }

            selectors.AddRange(app.Children
                .Where(c => c.IsChecked == true && !(whole && c.Type!.InAppSelection))
                .Select(c => c.Type!.Endpoint));
        }

        return selectors;
    }

    private void SetChecked(bool value, bool updateParent)
    {
        Set(ref _isChecked, value, nameof(IsChecked));
        if (updateParent)
        {
            Parent?.UpdateFromChildren();
        }
    }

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
