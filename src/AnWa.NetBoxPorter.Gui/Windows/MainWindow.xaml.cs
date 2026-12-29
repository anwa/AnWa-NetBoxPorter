using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

using AnWa.NetBoxPorter.Core;
using AnWa.NetBoxPorter.Core.Api;
using AnWa.NetBoxPorter.Core.Profiles;
using AnWa.NetBoxPorter.Core.Schema;
using AnWa.NetBoxPorter.Core.Security;

using AnWaSoft.Design.Wpf.Controls;
using AnWaSoft.Design.Wpf.Status;
using AnWaSoft.Design.Wpf.Theming;

using MaterialDesignThemes.Wpf;

using Microsoft.Extensions.Logging;

namespace AnWa.NetBoxPorter.Gui.Windows;

/// <summary>Profile management and connection test.</summary>
public partial class MainWindow : ChromeWindow
{
    private readonly ProfileStore _store;
    private readonly ConnectionTester _tester;
    private readonly INetBoxClientFactory _clientFactory;
    private readonly SchemaCache _schemaCache;
    private readonly ILogger<MainWindow> _logger;
    private readonly ThemeService _theme;
    private CancellationTokenSource? _testCancellation;
    private ManualWindow? _manual;
    private string? _selectFirst;

    public MainWindow(ProfileStore store, ConnectionTester tester, INetBoxClientFactory clientFactory, SchemaCache schemaCache, ThemeService theme,
        ILogger<MainWindow> logger)
    {
        _store = store;
        _tester = tester;
        _clientFactory = clientFactory;
        _schemaCache = schemaCache;
        _theme = theme;
        _logger = logger;
        InitializeComponent();
        Subtitle = AppVersion.Current;
        ShowTheme();
        InputBindings.Add(new KeyBinding(new ActionCommand(OpenManual), Key.F1, ModifierKeys.None));
        Loaded += (_, _) => ReloadProfiles(_selectFirst);
        Closing += (_, _) => _testCancellation?.Cancel();
    }

    private ConnectionProfile? Selected => ProfileList.SelectedItem as ConnectionProfile;

    private void ReloadProfiles(string? selectName)
    {
        IReadOnlyList<ConnectionProfile> profiles;
        try
        {
            profiles = _store.Load();
        }
        catch (ProfileException ex)
        {
            MessageDialog.Show(this, ex.Message, Title, StatusKind.Error);
            profiles = [];
        }

        ProfileList.ItemsSource = profiles;
        ProfileList.SelectedItem = profiles.FirstOrDefault(p => string.Equals(p.Name, selectName, StringComparison.OrdinalIgnoreCase))
            ?? profiles.FirstOrDefault();
        EmptyHint.Visibility = profiles.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        ConnectionProfile? profile = Selected;
        bool hasProfile = profile is not null;
        EditButton.IsEnabled = hasProfile;
        RemoveButton.IsEnabled = hasProfile;
        TestButton.IsEnabled = hasProfile && _testCancellation is null;
        ExportButton.IsEnabled = hasProfile && _testCancellation is null;
        ImportButton.IsEnabled = hasProfile && _testCancellation is null;

        ProfileLabel.Visibility = hasProfile ? Visibility.Visible : Visibility.Collapsed;
        ResultBanner.Visibility = Visibility.Collapsed;
        ServerLabel.Visibility = Visibility.Collapsed;
        ServerDetails.Children.Clear();
        ServerDetails.RowDefinitions.Clear();
        ShowWarnings(profile is null ? [] : ProfileValidation.Warnings(profile));

        FillDetails(ProfileDetails, profile is null ? [] :
        [
            ("Name", profile.Name),
            ("URL", profile.BaseUrl.ToString()),
            ("Token", profile.TokenScheme == TokenScheme.V2 ? L.T("v2 (Bearer), stored encrypted") : L.T("legacy (Token), stored encrypted")),
            ("TLS", profile.BaseUrl.Scheme == Uri.UriSchemeHttp ? L.T("not encrypted (http)")
                : profile.SkipCertificateValidation ? L.T("Certificate is not verified")
                : profile.CaCertificatePath is { } ca ? L.F($"own CA: {ca}")
                : L.T("Certificate is verified")),
            ("Timeout", $"{profile.Timeout.TotalSeconds:0} s"),
        ]);
    }

    private void OnProfileSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateSelection();

    private void OnProfileDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Selected is not null)
        {
            OnEditClick(sender, e);
        }
    }

    private void OnAddClick(object sender, RoutedEventArgs e)
    {
        var dialog = new ProfileWindow(_store, existing: null) { Owner = this };
        if (dialog.ShowDialog() == true && dialog.Result is { } profile)
        {
            ReloadProfiles(profile.Name);
        }
    }

    private void OnEditClick(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } current)
        {
            return;
        }

        var dialog = new ProfileWindow(_store, current) { Owner = this };
        if (dialog.ShowDialog() == true && dialog.Result is { } profile)
        {
            ReloadProfiles(profile.Name);
        }
    }

    private void OnRemoveClick(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } profile)
        {
            return;
        }

        if (!MessageDialog.Confirm(this, L.F($"Remove the profile “{profile.Name}” with its stored token?"), L.T("Remove profile"),
                L.T("Remove"), L.T("Cancel"), StatusKind.Warning))
        {
            return;
        }

        try
        {
            _store.Remove(profile.Name);
        }
        catch (ProfileException ex)
        {
            MessageDialog.Show(this, ex.Message, L.T("Remove profile"), StatusKind.Error);
        }

        ReloadProfiles(selectName: null);
    }

    private async void OnTestClick(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } profile || _testCancellation is not null)
        {
            return;
        }

        using var cancellation = new CancellationTokenSource();
        _testCancellation = cancellation;
        SetTesting(true);
        try
        {
            // The test runs on the thread pool (token decryption, HTTP, JSON); only the result comes back to the UI thread.
            ConnectionTestResult result = await Task.Run(() => _tester.TestAsync(profile, cancellation.Token), cancellation.Token);
            if (Selected == profile)
            {
                ShowResult(result);
            }
        }
        catch (OperationCanceledException)
        {
            ShowBanner(StatusKind.Neutral, PackIconKind.CancelOutline, L.T("Cancelled"), L.T("The connection test was cancelled."));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Connection test failed unexpectedly");
            ShowBanner(StatusKind.Error, PackIconKind.AlertCircle, L.T("Unexpected error"), ex.Message);
        }
        finally
        {
            _testCancellation = null;
            SetTesting(false);
        }
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => _testCancellation?.Cancel();

    private void OnExportClick(object sender, RoutedEventArgs e)
    {
        if (Selected is { } profile)
        {
            new ExportWindow(profile, _clientFactory, _schemaCache, _store, _logger) { Owner = this }.Show();
        }
    }

    private void OnImportClick(object sender, RoutedEventArgs e)
    {
        if (Selected is { } profile)
        {
            new ImportWindow(profile, _clientFactory, _schemaCache, _store, _logger) { Owner = this }.Show();
        }
    }

    private void SetTesting(bool testing)
    {
        TestButton.IsEnabled = !testing && Selected is not null;
        ExportButton.IsEnabled = !testing && Selected is not null;
        ImportButton.IsEnabled = !testing && Selected is not null;
        CancelButton.Visibility = testing ? Visibility.Visible : Visibility.Collapsed;
        TestProgress.Visibility = testing ? Visibility.Visible : Visibility.Collapsed;
        ProfileList.IsEnabled = !testing;
        EditButton.IsEnabled = !testing && Selected is not null;
        RemoveButton.IsEnabled = !testing && Selected is not null;
    }

    private void ShowResult(ConnectionTestResult result)
    {
        if (result.IsOk)
        {
            ShowBanner(result.Warnings.Count == 0 ? StatusKind.Ok : StatusKind.Warning,
                result.Warnings.Count == 0 ? PackIconKind.CheckCircle : PackIconKind.AlertCircle,
                L.T("Connection works"), L.T("NetBox can be reached, the token is accepted and the version is supported."));
        }
        else
        {
            string title = result.Outcome switch
            {
                ConnectionTestOutcome.ConnectionFailed => L.T("No connection"),
                ConnectionTestOutcome.AuthenticationFailed => L.T("Sign-in failed"),
                ConnectionTestOutcome.Unsupported => L.T("NetBox version not supported"),
                _ => L.T("Test failed"),
            };
            ShowBanner(StatusKind.Error, PackIconKind.CloseCircle, title, result.Error ?? string.Empty);
        }

        var rows = new List<(string, string)>();
        if (result.Status is { } status)
        {
            rows.Add(("Version", status.FullVersion ?? status.NetBoxVersion));
            rows.Add(("Python / Django", $"{status.PythonVersion ?? "?"} / {status.DjangoVersion ?? "?"}"));
            rows.Add(("Plugins", status.Plugins.Count == 0 ? L.T("none")
                : string.Join(", ", status.Plugins.Select(p => p.Value is null ? p.Key : $"{p.Key} {p.Value}"))));
        }

        if (result.User is { } user)
        {
            rows.Add((L.T("User"), user.Username));
            rows.Add((L.T("Groups"), user.Groups.Count == 0 ? L.T("none") : string.Join(", ", user.Groups)));
            rows.Add((L.T("Permissions"), user.Permissions.Count == 0 ? L.T("none assigned directly") : string.Join(", ", user.Permissions)));
        }

        ServerLabel.Visibility = rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        FillDetails(ServerDetails, rows);
        ShowWarnings(result.Warnings);
    }

    private void ShowBanner(StatusKind kind, PackIconKind icon, string title, string message)
    {
        StatusAssist.SetKind(ResultBanner, kind);
        StatusAssist.SetKind(ResultIcon, kind);
        ResultIcon.Kind = icon;
        ResultTitle.Text = title;
        ResultMessage.Text = message;
        ResultMessage.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        ResultBanner.Visibility = Visibility.Visible;
    }

    private void ShowWarnings(IReadOnlyList<string> warnings)
    {
        WarningList.ItemsSource = warnings;
        WarningsLabel.Visibility = warnings.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Two-column label/value rows.</summary>
    private static void FillDetails(Grid grid, IReadOnlyList<(string Label, string Value)> rows)
    {
        grid.Children.Clear();
        grid.RowDefinitions.Clear();
        grid.ColumnDefinitions.Clear();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        for (int i = 0; i < rows.Count; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new TextBlock { Text = rows[i].Label, Margin = new Thickness(0, 2, 12, 2) };
            label.SetResourceReference(StyleProperty, "AnWaSoft.Text.Muted");
            var value = new TextBlock { Text = rows[i].Value, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) };
            Grid.SetRow(label, i);
            Grid.SetRow(value, i);
            Grid.SetColumn(value, 1);
            grid.Children.Add(label);
            grid.Children.Add(value);
        }
    }

    /// <summary>Switches System → Light → Dark → System and saves the choice.</summary>
    private void OnThemeClick(object sender, RoutedEventArgs e)
    {
        ThemePreference next = ThemeService.Next(_theme.Preference);
        _theme.Apply(next);
        ShowTheme();
        try
        {
            _store.SaveTheme(next switch
            {
                ThemePreference.Light => UiTheme.Light,
                ThemePreference.Dark => UiTheme.Dark,
                _ => UiTheme.System,
            });
        }
        catch (ProfileException ex)
        {
            MessageDialog.Show(this, ex.Message, L.T("Theme not saved"), StatusKind.Warning);
        }
    }

    /// <summary>Switches between German and English and saves the choice for both programs.</summary>
    private void OnLanguageClick(object sender, RoutedEventArgs e)
    {
        string next = L.Language == L.German ? L.English : L.German;
        try
        {
            _store.SaveLanguage(next);
        }
        catch (ProfileException ex)
        {
            MessageDialog.Show(this, ex.Message, L.T("Language not saved"), StatusKind.Warning);
        }

        ((App)Application.Current).ChangeLanguage(next, this);
    }

    /// <summary>Takes over place, size and selected profile of the window in the other language.</summary>
    internal void TakePlaceOf(MainWindow other)
    {
        Rect bounds = other.WindowState == WindowState.Normal ? new Rect(other.Left, other.Top, other.Width, other.Height) : other.RestoreBounds;
        WindowStartupLocation = WindowStartupLocation.Manual;
        (Left, Top, Width, Height) = (bounds.Left, bounds.Top, bounds.Width, bounds.Height);
        WindowState = other.WindowState == WindowState.Maximized ? WindowState.Maximized : WindowState.Normal;
        _selectFirst = other.Selected?.Name;
    }

    private void ShowTheme()
    {
        ThemeIcon.Kind = ThemeService.IconFor(_theme.Preference);
        ThemeButton.ToolTip = _theme.Preference switch
        {
            ThemePreference.Light => L.T("Theme: light (click for dark)"),
            ThemePreference.Dark => L.T("Theme: dark (click for the Windows setting)"),
            _ => L.T("Theme: like Windows (click for light)"),
        };
    }

    private void OnManualClick(object sender, RoutedEventArgs e) => OpenManual();

    /// <summary>Opens the manual, or brings the open one to the front.</summary>
    private void OpenManual()
    {
        if (_manual is { IsLoaded: true })
        {
            _manual.Activate();
            return;
        }

        _manual = new ManualWindow { Owner = this };
        _manual.Closed += (_, _) => _manual = null;
        _manual.Show();
    }

    private void OnAboutClick(object sender, RoutedEventArgs e) =>
        new AboutWindow(_store.SettingsFile, _schemaCache.Directory) { Owner = this }.ShowDialog();
}
