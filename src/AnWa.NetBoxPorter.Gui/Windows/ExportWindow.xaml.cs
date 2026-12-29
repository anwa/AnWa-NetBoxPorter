using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;

using AnWa.NetBoxPorter.Core;
using AnWa.NetBoxPorter.Core.Api;
using AnWa.NetBoxPorter.Core.Export;
using AnWa.NetBoxPorter.Core.Profiles;
using AnWa.NetBoxPorter.Core.Schema;

using AnWaSoft.Design.Wpf.Controls;
using AnWaSoft.Design.Wpf.Status;

using MaterialDesignThemes.Wpf;

using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace AnWa.NetBoxPorter.Gui.Windows;

/// <summary>
/// Export of one profile: endpoint tree from the schema catalog, filters, format and target. Schema loading and export
/// run on the thread pool; progress and results are shown on the UI thread.
/// </summary>
public partial class ExportWindow : ChromeWindow
{
    private readonly ConnectionProfile _profile;
    private readonly INetBoxClientFactory _clientFactory;
    private readonly SchemaCache _schemaCache;
    private readonly ILogger _logger;
    private CancellationTokenSource? _work;
    private SchemaCatalog? _catalog;
    private readonly ProfileStore _store;
    private ObservableCollection<TypeNode> _tree = [];
    private TreeLayout _layout;

    public ExportWindow(ConnectionProfile profile, INetBoxClientFactory clientFactory, SchemaCache schemaCache, ProfileStore store, ILogger logger)
    {
        _profile = profile;
        _clientFactory = clientFactory;
        _schemaCache = schemaCache;
        _store = store;
        _logger = logger;
        InitializeComponent();
        _layout = store.LoadTreeLayout();
        (_layout == TreeLayout.Api ? ApiLayoutRadio : MenuLayoutRadio).IsChecked = true;
        Title = L.F($"Export from “{profile.Name}”");
        Subtitle = profile.BaseUrl.ToString();
        TargetBox.Text = DefaultTarget();
        Loaded += async (_, _) => await LoadCatalogAsync(refresh: false);
        Closing += (_, _) => _work?.Cancel();
    }

    private ExportFormat Format => JsonRadio.IsChecked == true ? ExportFormat.Json : ExportFormat.Yaml;

    private bool ToFolder => FolderRadio.IsChecked == true;

    private string DefaultTarget()
    {
        string folder = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string name = $"netbox-{_profile.Name}-{DateTime.Now:yyyyMMdd-HHmm}";
        return Path.Combine(folder, ToFolder ? name : name + ExportFileWriter.Extension(Format));
    }

    private async Task LoadCatalogAsync(bool refresh)
    {
        if (_work is not null)
        {
            return;
        }

        using var cancellation = new CancellationTokenSource();
        _work = cancellation;
        SetBusy(true, loading: true);
        CatalogInfo.Text = refresh ? L.T("Loading the schema from the server …") : L.T("Loading the schema …");
        try
        {
            // Status, schema download (up to minutes on a slow server) and parsing run on the thread pool.
            SchemaLoadResult loaded = await Task.Run(async () =>
            {
                using NetBoxClient client = _clientFactory.Create(_profile);
                return await _schemaCache.LoadAsync(client, refresh, cancellation.Token).ConfigureAwait(false);
            }, cancellation.Token);

            HashSet<string> previous = CheckedTypes();
            _catalog = loaded.Catalog;
            ShowTree(previous);
            CatalogInfo.Text = L.F($"NetBox {loaded.Catalog.NetBoxVersion}, {loaded.Catalog.Types.Count} endpoints")
                + (loaded.FromCache ? L.T(" (schema from the cache)") : string.Empty);
        }
        catch (OperationCanceledException)
        {
            CatalogInfo.Text = L.T("Loading the schema was cancelled.");
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            CatalogInfo.Text = L.T("The schema could not be loaded.");
            ShowBanner(StatusKind.Error, PackIconKind.CloseCircle, L.T("Schema not loaded"), ex.Message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Loading the schema failed unexpectedly");
            CatalogInfo.Text = L.T("The schema could not be loaded.");
            ShowBanner(StatusKind.Error, PackIconKind.AlertCircle, L.T("Unexpected error"), ex.Message);
        }
        finally
        {
            _work = null;
            SetBusy(false, loading: true);
        }
    }

    private async void OnExportClick(object sender, RoutedEventArgs e)
    {
        if (_work is not null || _catalog is not { } catalog)
        {
            return;
        }

        List<ObjectTypeInfo> types = TypeNode.Checked(_tree).Select(l => l.Info!).ToList();
        if (types.Count == 0)
        {
            ShowBanner(StatusKind.Warning, PackIconKind.AlertCircle, L.T("Nothing selected"), L.T("Select at least one endpoint."));
            return;
        }

        string target = TargetBox.Text.Trim();
        if (!TryCheckTarget(target, out string? targetError))
        {
            ShowBanner(StatusKind.Warning, PackIconKind.AlertCircle, L.T("Check the target"), targetError!);
            return;
        }

        List<ExportFilter> filters;
        IReadOnlyList<string> warnings;
        try
        {
            filters = FilterBox.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(ExportFilter.Parse)
                .ToList();
            warnings = Exporter.CheckFilters(types, filters, catalog);
        }
        catch (Exception ex) when (ex is FormatException or SchemaException)
        {
            ShowBanner(StatusKind.Warning, PackIconKind.AlertCircle, L.T("Check the filter"), ex.Message);
            return;
        }

        var request = new ExportRequest(catalog.Selectors(types), filters, WithDependencies: DependenciesBox.IsChecked == true);
        ExportFormat format = Format;
        using var cancellation = new CancellationTokenSource();
        _work = cancellation;
        SetBusy(true, loading: false);
        ResultBanner.Visibility = Visibility.Collapsed;
        ShowSummary(null);
        WarningList.ItemsSource = warnings;

        // Progress<T> is created on the UI thread and posts its reports back to it.
        var progress = new Progress<ExportProgress>(p =>
        {
            if (p.Phase != ExportPhase.Reading)
            {
                Progress.IsIndeterminate = true;
                ProgressText.Text = p.Phase == ExportPhase.Dependencies
                    ? L.F($"Dependencies: {p.Type} ({p.Read:N0})")
                    : L.F($"Keys for {p.Total:N0} referenced objects");
                return;
            }

            Progress.IsIndeterminate = false;
            Progress.Maximum = p.TypeCount;
            Progress.Value = p.TypeIndex - 1 + (p.Total == 0 ? 1 : (double)p.Read / p.Total);
            ProgressText.Text = L.F($"{p.TypeIndex}/{p.TypeCount} {p.Type}: {p.Read:N0} of {p.Total:N0}");
        });

        try
        {
            (ExportDocument document, IReadOnlyList<string> files) = await Task.Run(async () =>
            {
                using NetBoxClient client = _clientFactory.Create(_profile);
                var exporter = new Exporter(client, catalog);
                ExportDocument exported = await exporter.ExportAsync(request, _profile.Name, AppVersion.Current, progress, cancellation.Token).ConfigureAwait(false);
                return (exported, ExportFileWriter.Write(exported, target, format));
            }, cancellation.Token);

            string where = files.Count == 1 ? files[0] : L.F($"{files.Count} files in {target}");
            int dependencies = document.Dependencies.Values.Sum();
            ShowBanner(document.Warnings.Count == 0 ? StatusKind.Ok : StatusKind.Warning,
                document.Warnings.Count == 0 ? PackIconKind.CheckCircle : PackIconKind.AlertCircle,
                L.T("Export finished"),
                dependencies > 0
                    ? L.F($"{document.ObjectCount:N0} objects saved, {dependencies:N0} of them as dependencies: {where}")
                    : L.F($"{document.ObjectCount:N0} objects saved: {where}"));
            WarningList.ItemsSource = warnings.Concat(document.Warnings).ToList();
            ShowSummary(document);
        }
        catch (OperationCanceledException)
        {
            ShowBanner(StatusKind.Neutral, PackIconKind.CancelOutline, L.T("Cancelled"), L.T("The export was cancelled; no file was written."));
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            ShowBanner(StatusKind.Error, PackIconKind.CloseCircle, L.T("Export failed"), ex.Message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Export failed unexpectedly");
            ShowBanner(StatusKind.Error, PackIconKind.AlertCircle, L.T("Unexpected error"), ex.Message);
        }
        finally
        {
            _work = null;
            SetBusy(false, loading: false);
            ProgressText.Text = string.Empty;
        }
    }

    private static bool IsExpected(Exception ex) => ex is NetBoxConnectionException or NetBoxApiException or NetBoxUnsupportedException
        or SchemaException or ExportFileException or ProfileException or Core.Security.SecretProtectionException or IOException
        or UnauthorizedAccessException;

    private bool TryCheckTarget(string target, out string? error)
    {
        error = null;
        if (target.Length == 0)
        {
            error = L.T("Enter a target file or a target folder.");
        }
        else if (!Path.IsPathFullyQualified(target))
        {
            error = L.T("The target must be a complete path, e.g. C:\\Export\\netbox.yaml.");
        }
        else if (ToFolder && ExportFileWriter.FormatOfPath(target) is not null)
        {
            error = L.T("For “Folder, one file per type” enter a folder without a file extension.");
        }
        else if (!ToFolder && ExportFileWriter.FormatOfPath(target) != Format)
        {
            error = L.F($"The target file must end with {ExportFileWriter.Extension(Format)}.");
        }

        return error is null;
    }

    private void OnBrowseClick(object sender, RoutedEventArgs e)
    {
        string current = TargetBox.Text.Trim();
        if (ToFolder)
        {
            var dialog = new OpenFolderDialog { Title = L.T("Select target folder") };
            if (Path.IsPathFullyQualified(current) && Directory.Exists(Path.GetDirectoryName(current)))
            {
                dialog.InitialDirectory = Path.GetDirectoryName(current);
            }

            if (dialog.ShowDialog(this) == true)
            {
                TargetBox.Text = dialog.FolderName;
            }

            return;
        }

        var save = new SaveFileDialog
        {
            Title = L.T("Select target file"),
            Filter = Format == ExportFormat.Json ? "JSON (*.json)|*.json" : "YAML (*.yaml;*.yml)|*.yaml;*.yml",
            DefaultExt = ExportFileWriter.Extension(Format),
            FileName = Path.GetFileName(current),
        };
        if (Path.IsPathFullyQualified(current) && Directory.Exists(Path.GetDirectoryName(current)))
        {
            save.InitialDirectory = Path.GetDirectoryName(current);
        }

        if (save.ShowDialog(this) == true)
        {
            TargetBox.Text = save.FileName;
        }
    }

    /// <summary>Keeps the target in step with format and target kind: swaps the extension or removes it.</summary>
    private void OnFormatChanged(object sender, RoutedEventArgs e) => AdjustTarget();

    private void OnTargetKindChanged(object sender, RoutedEventArgs e) => AdjustTarget();

    private void AdjustTarget()
    {
        if (TargetBox is null)
        {
            return;
        }

        HintAssist.SetHint(TargetBox, ToFolder ? L.T("Target folder") : L.T("Target file"));
        string current = TargetBox.Text.Trim();
        if (current.Length == 0)
        {
            return;
        }

        string withoutExtension = ExportFileWriter.FormatOfPath(current) is not null ? Path.ChangeExtension(current, null) : current;
        TargetBox.Text = ToFolder ? withoutExtension : withoutExtension + ExportFileWriter.Extension(Format);
    }

    private async void OnReloadClick(object sender, RoutedEventArgs e) => await LoadCatalogAsync(refresh: true);

    private void OnClearClick(object sender, RoutedEventArgs e)
    {
        TypeNode.Check(_tree, new HashSet<string>());
    }

    private HashSet<string> CheckedTypes() =>
        TypeNode.Checked(_tree).Select(l => l.Type).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Builds the endpoint tree of the catalog in the chosen layout and checks <paramref name="checkedTypes"/>.</summary>
    private void ShowTree(HashSet<string> checkedTypes)
    {
        if (_catalog is not { } catalog)
        {
            return;
        }

        IEnumerable<TypeLeaf> leaves = catalog.Types.Select(t => new TypeLeaf(
            t.Name,
            t.Endpoint[(t.App.Length + 1)..],
            t.InAppSelection ? t.Name : L.F($"{t.Name} – only selectable on its own"),
            t.InAppSelection ? t.Endpoint : L.F($"{t.Endpoint} – only selectable on its own"),
            t.InAppSelection,
            t));
        _tree = TypeNode.Build(leaves, _layout, l => l.Count == 1 ? L.T("1 endpoint") : L.F($"{l.Count} endpoints"), checkedTypes, () => { });
        EndpointTree.ItemsSource = _tree;
    }

    /// <summary>Switches between the NetBox menu and the API apps; the checked endpoints stay checked.</summary>
    private void OnLayoutChanged(object sender, RoutedEventArgs e)
    {
        TreeLayout layout = ApiLayoutRadio.IsChecked == true ? TreeLayout.Api : TreeLayout.Menu;
        if (EndpointTree is null || layout == _layout)
        {
            return;
        }

        _layout = layout;
        ShowTree(CheckedTypes());
        SaveLayout(_store, layout);
    }

    /// <summary>Saves the tree layout for the next window; a failure only costs the setting.</summary>
    internal static void SaveLayout(ProfileStore store, TreeLayout layout)
    {
        try
        {
            store.SaveTreeLayout(layout);
        }
        catch (ProfileException)
        {
            // The layout is a convenience; the settings file reports its problems where profiles are edited.
        }
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => _work?.Cancel();

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void SetBusy(bool busy, bool loading)
    {
        ExportButton.IsEnabled = !busy;
        ReloadButton.IsEnabled = !busy;
        ClearButton.IsEnabled = !busy;
        EndpointTree.IsEnabled = !busy;
        CancelButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        LoadProgress.Visibility = busy && loading ? Visibility.Visible : Visibility.Collapsed;
        Progress.Visibility = busy && !loading ? Visibility.Visible : Visibility.Collapsed;
        Progress.IsIndeterminate = true;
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

    /// <summary>Objects per type of the last export; types without objects are left out.</summary>
    private void ShowSummary(ExportDocument? document)
    {
        SummaryGrid.Children.Clear();
        SummaryGrid.RowDefinitions.Clear();
        SummaryGrid.ColumnDefinitions.Clear();
        List<KeyValuePair<string, List<System.Text.Json.Nodes.JsonObject>>> rows = document?.Objects.Where(o => o.Value.Count > 0).ToList() ?? [];
        SummaryLabel.Visibility = rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SummaryGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        SummaryGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (int i = 0; i < rows.Count; i++)
        {
            SummaryGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            int added = document!.Dependencies.GetValueOrDefault(rows[i].Key);
            var type = new TextBlock
            {
                Text = added > 0 ? L.F($"{rows[i].Key} ({added:N0} of them dependencies)") : rows[i].Key,
                Margin = new Thickness(0, 2, 12, 2),
            };
            var count = new TextBlock
            {
                Text = rows[i].Value.Count.ToString("N0", CultureInfo.CurrentCulture),
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 2, 0, 2),
            };
            Grid.SetRow(type, i);
            Grid.SetRow(count, i);
            Grid.SetColumn(count, 1);
            SummaryGrid.Children.Add(type);
            SummaryGrid.Children.Add(count);
        }
    }
}
