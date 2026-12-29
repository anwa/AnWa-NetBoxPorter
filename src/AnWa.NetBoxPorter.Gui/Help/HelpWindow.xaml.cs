using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

using AnWa.NetBoxPorter.Core.Help;

using AnWaSoft.Design.Wpf.Controls;
using AnWaSoft.Design.Wpf.Status;

namespace AnWa.NetBoxPorter.Gui.Help;

/// <summary>The manual with its topics, a search and the way back after a link.</summary>
public partial class HelpWindow : ChromeWindow
{
    private readonly Stack<HelpTopic> _history = [];
    private HelpTopic? _shown;

    private HelpWindow()
    {
        InitializeComponent();
        TopicList.ItemsSource = HelpBook.Default.Topics;
    }

    /// <summary>
    /// Shows a topic. A new window takes the place of an open one, because a dialog blocks the windows that were open
    /// before it. It belongs to the main window and so stays when the dialog closes.
    /// </summary>
    public static void Open(string id)
    {
        HelpWindow? open = Application.Current.Windows.OfType<HelpWindow>().FirstOrDefault();
        var window = new HelpWindow();
        if (Application.Current.MainWindow is { IsVisible: true } main)
        {
            window.Owner = main;
        }

        if (open is { WindowState: WindowState.Normal })
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            (window.Left, window.Top, window.Width, window.Height) = (open.Left, open.Top, open.Width, open.Height);
        }

        open?.Close();
        window.Select(HelpBook.Default.FindNamed(id) ?? HelpBook.Default.Topics[0]);
        window.Show();
        window.Activate();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        switch (e.Key == Key.System ? e.SystemKey : e.Key)
        {
            case Key.Escape when SearchBox.Text.Length > 0:
                SearchBox.Clear();
                break;
            case Key.Escape:
                Close();
                break;
            case Key.F when Keyboard.Modifiers == ModifierKeys.Control:
                SearchBox.Focus();
                SearchBox.SelectAll();
                break;
            case Key.Left when Keyboard.Modifiers == ModifierKeys.Alt:
                GoBack();
                break;
            default:
                base.OnPreviewKeyDown(e);
                return;
        }

        e.Handled = true;
    }

    private void Select(HelpTopic topic)
    {
        if (!TopicList.Items.Contains(topic))
        {
            SearchBox.Clear();
        }

        TopicList.SelectedItem = topic;
        TopicList.ScrollIntoView(topic);
    }

    private void Show(HelpTopic topic)
    {
        _shown = topic;
        Page.Document = HelpPage.Create(topic, HelpBook.Words(SearchBox.Text), OpenLink);
        BackButton.IsEnabled = _history.Count > 0;
    }

    private void GoBack()
    {
        if (_history.TryPop(out HelpTopic? topic))
        {
            _shown = null;
            Select(topic);
            Show(topic);
        }
    }

    private void OpenLink(string target)
    {
        if (target.StartsWith('#'))
        {
            if (HelpBook.Default.Find(target[1..]) is { } topic)
            {
                Select(topic);
            }

            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
        }
        catch (Win32Exception ex)
        {
            MessageDialog.Show(this, L.F($"The link could not be opened: {target}") + "\n\n" + ex.Message, L.T("Manual"), StatusKind.Error);
        }
    }

    private void OnBackClick(object sender, RoutedEventArgs e) => GoBack();

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        IReadOnlyList<HelpTopic> found = HelpBook.Default.Search(SearchBox.Text);
        HelpTopic? shown = _shown;
        TopicList.ItemsSource = found;
        EmptyText.Visibility = found.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        // The best match is shown while typing; without a search the page stays.
        TopicList.SelectedItem = SearchBox.Text.Trim().Length > 0 ? found.FirstOrDefault() : shown;
        if (TopicList.SelectedItem is HelpTopic topic)
        {
            TopicList.ScrollIntoView(topic);
            Show(topic);
        }
    }

    private void OnTopicSelected(object sender, SelectionChangedEventArgs e)
    {
        if (TopicList.SelectedItem is not HelpTopic topic || topic == _shown)
        {
            return;
        }

        if (_shown is not null && !SearchBox.IsKeyboardFocusWithin)
        {
            _history.Push(_shown);
        }

        Show(topic);
    }
}
