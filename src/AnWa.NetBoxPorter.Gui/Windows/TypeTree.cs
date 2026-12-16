using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

using AnWa.NetBoxPorter.Core.Profiles;
using AnWa.NetBoxPorter.Core.Schema;

namespace AnWa.NetBoxPorter.Gui.Windows;

/// <summary>An object type for the tree: its name, its endpoint label in the API view and the detail text.</summary>
/// <param name="Type">Object type, for example <c>dcim.device</c>.</param>
/// <param name="ApiLabel">Label in the API view, for example <c>devices</c>.</param>
/// <param name="ApiDetail">Detail in the API view.</param>
/// <param name="MenuDetail">Detail in the menu view.</param>
/// <param name="InGroupSelection">Checking a group checks this type; false for personal data such as bookmarks.</param>
/// <param name="Info">The schema type in the export window; null in the import window.</param>
public sealed record TypeLeaf(string Type, string ApiLabel, string ApiDetail, string MenuDetail, bool InGroupSelection = true, ObjectTypeInfo? Info = null);

/// <summary>
/// A checkable node of the object type tree: a menu or group of the NetBox menu, an API app, or one object type.
/// Checking a group checks the types of its group selection; a group shows checked, unchecked or partly checked.
/// </summary>
public sealed class TypeNode : INotifyPropertyChanged
{
    private bool? _isChecked = false;
    private bool _isExpanded;

    private TypeNode(string label, string detail, TypeLeaf? leaf)
    {
        Label = label;
        Detail = detail;
        Leaf = leaf;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Label { get; }

    public string Detail { get; }

    /// <summary>The object type of a leaf; null for a group.</summary>
    public TypeLeaf? Leaf { get; }

    public TypeNode? Parent { get; private set; }

    public ObservableCollection<TypeNode> Children { get; } = [];

    /// <summary>Called on the root when the user changes a check box below it.</summary>
    private Action? Changed { get; set; }

    public bool IsExpanded
    {
        get => _isExpanded;
        set => Set(ref _isExpanded, value);
    }

    public bool? IsChecked
    {
        get => _isChecked;
        set
        {
            bool target = value ?? false;
            if (Leaf is null)
            {
                foreach (TypeNode leaf in LeavesOf(this))
                {
                    leaf.Set(ref leaf._isChecked, target && leaf.Leaf!.InGroupSelection, nameof(IsChecked));
                }

                UpdateGroups(this);
            }
            else
            {
                Set(ref _isChecked, target);
            }

            Parent?.UpdateAncestors();
            Root.Changed?.Invoke();
        }
    }

    private TypeNode Root => Parent?.Root ?? this;

    /// <summary>
    /// Builds the tree in <paramref name="layout"/>: menus and groups of the NetBox menu with the German labels, or
    /// API apps with their endpoints. <paramref name="groupDetail"/> describes the leaves of a group.
    /// </summary>
    public static ObservableCollection<TypeNode> Build(IEnumerable<TypeLeaf> leaves, TreeLayout layout, Func<IReadOnlyList<TypeLeaf>, string> groupDetail,
        ISet<string> checkedTypes, Action changed)
    {
        ArgumentNullException.ThrowIfNull(leaves);
        ArgumentNullException.ThrowIfNull(groupDetail);
        ArgumentNullException.ThrowIfNull(checkedTypes);
        var byType = leaves.ToDictionary(l => l.Type, StringComparer.OrdinalIgnoreCase);
        var roots = new ObservableCollection<TypeNode>();
        if (layout == TreeLayout.Menu)
        {
            List<MenuEntry> arranged = NetBoxMenu.Arrange(byType.Keys);
            foreach (IGrouping<string, MenuEntry> menu in arranged.GroupBy(e => e.Menu))
            {
                TypeNode menuNode = Group(menu.Key, menu.Select(e => byType[e.Type]).ToList(), groupDetail, changed);
                foreach (IGrouping<string, MenuEntry> group in menu.GroupBy(e => e.Group))
                {
                    TypeNode groupNode = Group(group.Key, group.Select(e => byType[e.Type]).ToList(), groupDetail, null);
                    groupNode.Parent = menuNode;
                    groupNode.IsExpanded = true;
                    foreach (MenuEntry entry in group)
                    {
                        TypeLeaf leaf = byType[entry.Type];
                        groupNode.Children.Add(new TypeNode(entry.Label, leaf.MenuDetail, leaf) { Parent = groupNode });
                    }

                    menuNode.Children.Add(groupNode);
                }

                roots.Add(menuNode);
            }
        }
        else
        {
            foreach (IGrouping<string, TypeLeaf> app in byType.Values.OrderBy(l => l.Type, StringComparer.Ordinal).GroupBy(l => AppOf(l.Type)))
            {
                TypeNode appNode = Group(app.Key, app.ToList(), groupDetail, changed);
                foreach (TypeLeaf leaf in app.OrderBy(l => l.ApiLabel, StringComparer.Ordinal))
                {
                    appNode.Children.Add(new TypeNode(leaf.ApiLabel, leaf.ApiDetail, leaf) { Parent = appNode });
                }

                roots.Add(appNode);
            }
        }

        Check(roots, checkedTypes);
        return roots;
    }

    /// <summary>The checked object types.</summary>
    public static List<TypeLeaf> Checked(IEnumerable<TypeNode> roots) =>
        roots.SelectMany(LeavesOf).Where(n => n._isChecked == true).Select(n => n.Leaf!).ToList();

    /// <summary>Checks exactly the given object types, without reporting a change.</summary>
    public static void Check(IEnumerable<TypeNode> roots, ISet<string> types)
    {
        foreach (TypeNode root in roots)
        {
            foreach (TypeNode leaf in LeavesOf(root))
            {
                leaf.Set(ref leaf._isChecked, types.Contains(leaf.Leaf!.Type), nameof(IsChecked));
            }

            UpdateGroups(root);
        }
    }

    private static TypeNode Group(string label, IReadOnlyList<TypeLeaf> leaves, Func<IReadOnlyList<TypeLeaf>, string> groupDetail, Action? changed) =>
        new(label, groupDetail(leaves), null) { Changed = changed };

    private static string AppOf(string type) => type.Split('.')[0];

    private static IEnumerable<TypeNode> LeavesOf(TypeNode node) =>
        node.Leaf is not null ? [node] : node.Children.SelectMany(LeavesOf);

    // Recomputes the state of every group below and including node from its leaves.
    private static void UpdateGroups(TypeNode node)
    {
        if (node.Leaf is not null)
        {
            return;
        }

        foreach (TypeNode child in node.Children)
        {
            UpdateGroups(child);
        }

        node.UpdateFromChildren();
    }

    private void UpdateAncestors()
    {
        UpdateFromChildren();
        Parent?.UpdateAncestors();
    }

    private void UpdateFromChildren()
    {
        bool? state = Children.All(c => c._isChecked == true) ? true
            : Children.All(c => c._isChecked == false) ? false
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
