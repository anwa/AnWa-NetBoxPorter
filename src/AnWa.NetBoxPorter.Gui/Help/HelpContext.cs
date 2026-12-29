using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

using AnWaSoft.Design.Wpf.Controls;

using MaterialDesignThemes.Wpf;

namespace AnWa.NetBoxPorter.Gui.Help;

/// <summary>
/// Assigns a topic of the manual (an anchor of the German one) to a window or a part of it. F1 opens the topic of the focused part. A window with a
/// topic and without its own title bar content gets the help button there.
/// </summary>
public static class HelpContext
{
    private const string FirstTopic = "der-ablauf";

    public static readonly DependencyProperty TopicProperty = DependencyProperty.RegisterAttached("Topic", typeof(string), typeof(HelpContext), new PropertyMetadata(null, OnTopicChanged));

    public static string? GetTopic(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (string?)element.GetValue(TopicProperty);
    }

    public static void SetTopic(DependencyObject element, string? value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(TopicProperty, value);
    }

    /// <summary>Makes F1 work in every window, also in dialogs.</summary>
    public static void Register() =>
        CommandManager.RegisterClassCommandBinding(typeof(Window), new CommandBinding(ApplicationCommands.Help, (sender, _) => Open((Window)sender)));

    /// <summary>Opens the topic of the focused part of the window; a small question has the one of the window behind it.</summary>
    public static void Open(Window window)
    {
        if (window is HelpWindow)
        {
            return;
        }

        string? topic = Keyboard.FocusedElement is DependencyObject focused && Window.GetWindow(focused) == window ? Of(focused) : null;
        for (Window? current = window; topic is null && current is not null; current = current.Owner)
        {
            topic = GetTopic(current);
        }

        HelpWindow.Open(topic ?? FirstTopic);
    }

    private static string? Of(DependencyObject? element)
    {
        while (element is not null)
        {
            if (GetTopic(element) is { } topic)
            {
                return topic;
            }

            element = (element is Visual ? VisualTreeHelper.GetParent(element) : null) ?? LogicalTreeHelper.GetParent(element);
        }

        return null;
    }

    private static void OnTopicChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (element is ChromeWindow window && e.OldValue is null)
        {
            window.Loaded += (_, _) => window.TitleBarContent ??= CreateButton(window);
        }
    }

    private static Button CreateButton(Window window)
    {
        // Without the focus, so that the topic is the one of the field that the user works on.
        var button = new Button { Content = new PackIcon { Kind = PackIconKind.HelpCircleOutline, Width = 22, Height = 22 }, ToolTip = L.T("Manual (F1)"), Focusable = false };
        button.SetResourceReference(FrameworkElement.StyleProperty, "AnWaSoft.TitleBarButton");
        AutomationProperties.SetName(button, L.T("Manual"));
        button.Click += (_, _) => Open(window);
        return button;
    }
}
