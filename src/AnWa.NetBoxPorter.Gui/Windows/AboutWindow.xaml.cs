using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

using AnWa.NetBoxPorter.Core;

using AnWaSoft.Design.Wpf.Controls;

namespace AnWa.NetBoxPorter.Gui.Windows;

/// <summary>Version, runtime, paths and license of the application; L.T("Copy") puts them on the clipboard for a bug report.</summary>
public partial class AboutWindow : ChromeWindow
{
    private const string ProjectUrl = "https://github.com/anwa/AnWa-NetBoxPorter";

    private readonly List<KeyValuePair<string, string>> _facts;

    public AboutWindow(string settingsFile, string schemaCacheDirectory)
    {
        InitializeComponent();
        Assembly app = typeof(AboutWindow).Assembly;
        _facts =
        [
            new("Version", AppVersion.Current),
            new(L.T("Runtime"), RuntimeInformation.FrameworkDescription),
            new(L.T("Operating system"), $"{RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})"),
            new(L.T("Program folder"), AppContext.BaseDirectory.TrimEnd('\\')),
            new(L.T("Settings"), settingsFile),
            new(L.T("Schema cache"), schemaCacheDirectory),
            new(L.T("Project page"), ProjectUrl),
            new(L.T("License"), L.T("MIT License")),
        ];

        TitleText.Text = "AnWa NetBoxPorter " + AppVersion.Current;
        FactList.ItemsSource = _facts;
        CopyrightText.Text = app.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright ?? string.Empty;
    }

    private void OnCopyClick(object sender, RoutedEventArgs e)
    {
        var text = new StringBuilder("AnWa NetBoxPorter").AppendLine();
        foreach ((string key, string value) in _facts)
        {
            text.Append(key).Append(": ").AppendLine(value);
        }

        try
        {
            Clipboard.SetText(text.ToString());
            CopiedText.Text = L.T("Copied to the clipboard.");
        }
        catch (COMException)
        {
            CopiedText.Text = L.T("The clipboard is in use; please try again.");
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
