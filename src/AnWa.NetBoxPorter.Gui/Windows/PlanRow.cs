using System.ComponentModel;

using AnWa.NetBoxPorter.Core.Import;

namespace AnWa.NetBoxPorter.Gui.Windows;

/// <summary>One row of the plan or result table. <see cref="Selected"/> is the check box of objects that can be written.</summary>
public sealed class PlanRow(string step, string action, string type, string label, string details, PlanAction kind, PlanEntry? entry = null,
    bool selectable = false, bool selected = false) : INotifyPropertyChanged
{
    private bool _selected = selected;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The user changed the check box: the row and its new state.</summary>
    internal Action<PlanRow, bool>? SelectionChanged { get; set; }

    public string Step { get; } = step;

    public string Action { get; } = action;

    public string Type { get; } = type;

    public string Label { get; } = label;

    public string Details { get; } = details;

    public PlanAction Kind { get; } = kind;

    public PlanEntry? Entry { get; } = entry;

    public bool Selectable { get; } = selectable;

    public bool Selected
    {
        get => _selected;
        set
        {
            if (_selected != value)
            {
                Show(value);
                SelectionChanged?.Invoke(this, value);
            }
        }
    }

    /// <summary>Shows a state set by the selection, without reporting it as a change of the user.</summary>
    internal void Show(bool selected)
    {
        if (_selected != selected)
        {
            _selected = selected;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Selected)));
        }
    }
}
