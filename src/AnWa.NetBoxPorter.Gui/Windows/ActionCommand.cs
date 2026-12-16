using System.Windows.Input;

namespace AnWa.NetBoxPorter.Gui.Windows;

/// <summary>Minimal command for key bindings.</summary>
internal sealed class ActionCommand(Action action) : ICommand
{
    public event EventHandler? CanExecuteChanged
    {
        add { }
        remove { }
    }

    public bool CanExecute(object? parameter) => true;

    public void Execute(object? parameter) => action();
}
