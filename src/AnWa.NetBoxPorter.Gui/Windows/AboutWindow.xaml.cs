using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

using AnWa.NetBoxPorter.Core;

using AnWaSoft.Design.Wpf.Controls;

namespace AnWa.NetBoxPorter.Gui.Windows;

/// <summary>Version, runtime, paths and license of the application; "Kopieren" puts them on the clipboard for a bug report.</summary>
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
            new("Laufzeit", RuntimeInformation.FrameworkDescription),
            new("Betriebssystem", $"{RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})"),
            new("Programmordner", AppContext.BaseDirectory.TrimEnd('\\')),
            new("Einstellungen", settingsFile),
            new("Schema-Cache", schemaCacheDirectory),
            new("Projektseite", ProjectUrl),
            new("Lizenz", "MIT-Lizenz"),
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
            CopiedText.Text = "In die Zwischenablage kopiert.";
        }
        catch (COMException)
        {
            CopiedText.Text = "Die Zwischenablage ist belegt; bitte noch einmal versuchen.";
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
