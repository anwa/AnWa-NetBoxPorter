using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;

using AnWa.NetBoxPorter.Core.Api;
using AnWa.NetBoxPorter.Core.Export;
using AnWa.NetBoxPorter.Core.Import;
using AnWa.NetBoxPorter.Core.Profiles;
using AnWa.NetBoxPorter.Core.Schema;

using AnWaSoft.Design.Wpf.Controls;
using AnWaSoft.Design.Wpf.Status;

using MaterialDesignThemes.Wpf;

using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace AnWa.NetBoxPorter.Gui.Windows;

/// <summary>
/// Import into one profile (the target): load an export file or folder, choose its object types, choose the mode, make
/// the plan, choose its objects and L.T("Apply") to apply it. Reading, schema loading, planning and applying run on the
/// thread pool; results are shown on the UI thread.
/// </summary>
public partial class ImportWindow : ChromeWindow
{
    private readonly ConnectionProfile _profile;
    private readonly INetBoxClientFactory _clientFactory;
    private readonly SchemaCache _schemaCache;
    private readonly ILogger _logger;
    private CancellationTokenSource? _work;
    private List<PlanRow> _rows = [];
    private ImportPlan? _plan;
    private SchemaCatalog? _catalog;
    private IReadOnlyList<ImportFile> _files = [];
    private ImportResult? _result;
    private PlanSelection? _selection;
    private Dictionary<PlanEntry, PlanRow> _rowsByEntry = [];
    private ImportSet? _set;
    private string? _loadedSource;
    private ObservableCollection<TypeNode> _types = [];
    private readonly ProfileStore _store;
    private TreeLayout _layout;

    public ImportWindow(ConnectionProfile profile, INetBoxClientFactory clientFactory, SchemaCache schemaCache, ProfileStore store, ILogger logger)
    {
        _profile = profile;
        _clientFactory = clientFactory;
        _schemaCache = schemaCache;
        _store = store;
        _logger = logger;
        InitializeComponent();
        _layout = store.LoadTreeLayout();
        (_layout == TreeLayout.Api ? ApiLayoutRadio : MenuLayoutRadio).IsChecked = true;
        Title = L.F($"Import into “{profile.Name}”");
        Subtitle = profile.BaseUrl.ToString();
        Closing += (_, _) => _work?.Cancel();
    }

    private ImportMode Mode => CreateOnlyRadio.IsChecked == true ? ImportMode.CreateOnly
        : UpdateOnlyRadio.IsChecked == true ? ImportMode.UpdateOnly
        : ImportMode.Upsert;

    private async void OnPlanClick(object sender, RoutedEventArgs e)
    {
        if (_work is not null)
        {
            return;
        }

        if (_set is not { } loadedSet)
        {
            ShowBanner(StatusKind.Warning, PackIconKind.AlertCircle, L.T("No export file loaded"), L.T("Load an export file or a folder above first."));
            return;
        }

        List<string> types = CheckedTypes();
        if (types.Count == 0)
        {
            ShowBanner(StatusKind.Warning, PackIconKind.AlertCircle, L.T("No endpoints selected"), L.T("Tick at least one object type on the left."));
            return;
        }

        ImportSet input = loadedSet.Only(types);
        ImportMode mode = Mode;
        using var cancellation = new CancellationTokenSource();
        _work = cancellation;
        ClearPlan();
        SetBusy(true);
        ProgressText.Text = L.T("Loading the schema …");

        // Progress<T> is created on the UI thread and posts its reports back to it.
        var progress = new Progress<ImportProgress>(p => ProgressText.Text = p.Phase switch
        {
            ImportPhase.Lookup => L.F($"{p.Done}/{p.Total} looked up in the target: {p.Type}"),
            ImportPhase.Keys => L.F($"Keys for {p.Total:N0} objects in the target"),
            _ => L.F($"Plan for {p.Total:N0} objects"),
        });

        try
        {
            (ImportSet set, ImportPlan plan, SchemaCatalog catalog) = await Task.Run(async () =>
            {
                using NetBoxClient client = _clientFactory.Create(_profile);
                SchemaLoadResult schema = await _schemaCache.LoadAsync(client, refresh: false, cancellation.Token).ConfigureAwait(false);
                ImportPlan planned = await new ImportPlanner(client, schema.Catalog).PlanAsync(input, mode, progress, cancellation.Token).ConfigureAwait(false);
                return (input, planned, schema.Catalog);
            }, cancellation.Token);

            ShowPlan(set, plan);
            _files = set.Files;
            SetPlan(plan, catalog);
        }
        catch (OperationCanceledException)
        {
            ShowBanner(StatusKind.Neutral, PackIconKind.CancelOutline, L.T("Cancelled"), L.T("The plan was cancelled."));
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            ShowBanner(StatusKind.Error, PackIconKind.CloseCircle, L.T("Plan not created"), ex.Message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Import planning failed unexpectedly");
            ShowBanner(StatusKind.Error, PackIconKind.AlertCircle, L.T("Unexpected error"), ex.Message);
        }
        finally
        {
            _work = null;
            SetBusy(false);
            ProgressText.Text = string.Empty;
        }
    }

    private void ShowPlan(ImportSet set, ImportPlan plan)
    {
        string counts = L.F($"{plan.Count(PlanAction.Create):N0} new, {plan.Count(PlanAction.Update):N0} updated, {plan.Count(PlanAction.Unchanged):N0} unchanged, {plan.Count(PlanAction.Skip):N0} skipped, {plan.Count(PlanAction.Error):N0} errors");
        string deferred = plan.DeferredCount == 0 ? string.Empty
            : plan.DeferredCount == 1 ? L.T(" 1 object gets references in a second step.")
            : L.F($" {plan.DeferredCount:N0} objects get references in a second step.");
        string sources = string.Join(", ", set.Files.Select(f => f.Header.SourceProfile).Distinct(StringComparer.Ordinal));
        string next = plan.Count(PlanAction.Create) + plan.Count(PlanAction.Update) == 0 ? L.T(" There is nothing to import.")
            : plan.HasErrors ? L.T(" You can only apply it when the errors are fixed or the objects without errors shall be imported.")
            : L.T(" Nothing has been changed in the target yet.");
        string message = L.F($"{set.ObjectCount:N0} objects from {sources}: {counts}.{deferred}{next}");
        if (plan.HasErrors)
        {
            ShowBanner(StatusKind.Error, PackIconKind.CloseCircle, L.T("Plan with errors"), message);
        }
        else
        {
            ShowBanner(plan.Warnings.Count == 0 ? StatusKind.Ok : StatusKind.Warning, PackIconKind.CheckCircle, L.T("Plan created"), message);
        }

        WarningList.ItemsSource = plan.Warnings;
        _rows = plan.Entries.Select(e => new PlanRow(
            e.Step == 0 ? string.Empty : e.Step.ToString(CultureInfo.CurrentCulture),
            PlanText.Action(e.Action),
            e.Type,
            e.Label,
            PlanText.Details(e),
            e.Action,
            e,
            PlanSelection.IsSelectable(e),
            PlanSelection.IsSelectable(e))
        { SelectionChanged = OnRowSelectionChanged }).ToList();
        _rowsByEntry = _rows.Where(r => r.Entry is not null).ToDictionary(r => r.Entry!);
        ApplyFilter();
    }

    /// <summary>The user checked or unchecked a row: the selection adds or removes the objects that belong to it.</summary>
    private void OnRowSelectionChanged(PlanRow row, bool selected)
    {
        if (_selection is null || _work is not null || row.Entry is not { } entry)
        {
            row.Show(!selected);
            return;
        }

        IReadOnlyList<PlanEntry> changed = _selection.Set(entry, selected);
        foreach (PlanEntry other in changed.Skip(1))
        {
            _rowsByEntry[other].Show(selected);
        }

        string also = changed.Count <= 1 ? string.Empty
            : selected ? L.F($" {changed.Count - 1:N0} more objects that “{entry.Label}” needs were selected too.")
            : L.F($" {changed.Count - 1:N0} more objects that need “{entry.Label}” were deselected too.");
        ShowSelection(also);
    }

    private void OnSelectAllClick(object sender, RoutedEventArgs e) => SetAll(true);

    private void OnSelectNoneClick(object sender, RoutedEventArgs e) => SetAll(false);

    private void SetAll(bool selected)
    {
        if (_selection is null || _work is not null)
        {
            return;
        }

        if (selected)
        {
            _selection.SelectAll();
        }
        else
        {
            _selection.SelectNone();
        }

        foreach (PlanRow row in _rows.Where(r => r.Selectable))
        {
            row.Show(selected);
        }

        ShowSelection(string.Empty);
    }

    private void ShowSelection(string extra)
    {
        if (_selection is null)
        {
            SelectionText.Visibility = Visibility.Collapsed;
            return;
        }

        SelectionText.Text = L.F($"{_selection.Count:N0} of {_selection.SelectableCount:N0} objects selected: {_selection.CountOf(PlanAction.Create):N0} to create, {_selection.CountOf(PlanAction.Update):N0} to update.")
            + " " + L.T("New objects are always imported together with the new objects they refer to.") + extra;
        SelectionText.Visibility = Visibility.Visible;
        UpdateApplyButton();
    }

    private async void OnApplyClick(object sender, RoutedEventArgs e)
    {
        if (_work is not null || _plan is not { } plan || _catalog is not { } catalog || _selection is not { } selection)
        {
            return;
        }

        bool skipErrors = SkipErrorsCheck.IsChecked == true;
        string errors = plan.HasErrors ? L.F($" {plan.Count(PlanAction.Error):N0} objects with errors are left out.") : string.Empty;
        int left = selection.SelectableCount - selection.Count;
        string unselected = left == 0 ? string.Empty : L.F($" {left:N0} objects that are not selected are skipped.");
        if (!MessageDialog.Confirm(this,
                L.F($"Create {selection.CountOf(PlanAction.Create):N0} objects and update {selection.CountOf(PlanAction.Update):N0} in “{_profile.Name}”?{unselected}{errors}"),
                L.T("Apply import"), L.T("Apply"), L.T("Cancel"), StatusKind.Warning))
        {
            return;
        }

        using var cancellation = new CancellationTokenSource();
        _work = cancellation;
        SetPlan(null, null);
        SetBusy(true);
        ProgressText.Text = L.T("Import is running …");
        var progress = new Progress<ApplyProgress>(p => ProgressText.Text = L.F($"Step {p.Step}: {p.Done + 1:N0}/{p.Total:N0} {p.Type}"));

        try
        {
            ImportResult result = await Task.Run(async () =>
            {
                using NetBoxClient client = _clientFactory.Create(_profile);
                return await new ImportApplier(client, catalog).ApplyAsync(plan, skipErrors, progress, cancellation.Token, selection: selection).ConfigureAwait(false);
            }, CancellationToken.None);

            ShowResult(result);
            SetResult(result);
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            ShowBanner(StatusKind.Error, PackIconKind.CloseCircle, L.T("Import not carried out"), ex.Message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Import failed unexpectedly");
            ShowBanner(StatusKind.Error, PackIconKind.AlertCircle, L.T("Unexpected error"), ex.Message);
        }
        finally
        {
            _work = null;
            SetBusy(false);
            ProgressText.Text = string.Empty;
        }
    }

    private void ShowResult(ImportResult result)
    {
        string counts = L.F($"{result.Count(ApplyOutcome.Created):N0} created, {result.Count(ApplyOutcome.Updated):N0} updated, {result.Count(ApplyOutcome.Failed):N0} failed, {result.Count(ApplyOutcome.NotRun):N0} not carried out.")
            + " " + PlanText.Requests(result);
        if (result.AbortReason is { } reason)
        {
            ShowBanner(StatusKind.Error, PackIconKind.CloseCircle, L.T("Import ended early"), $"{reason} {counts}");
        }
        else if (result.Cancelled)
        {
            ShowBanner(StatusKind.Warning, PackIconKind.CancelOutline, L.T("Import cancelled"), counts);
        }
        else if (result.HasFailures)
        {
            ShowBanner(StatusKind.Error, PackIconKind.CloseCircle, L.T("Import with errors"), counts);
        }
        else
        {
            ShowBanner(StatusKind.Ok, PackIconKind.CheckCircle, L.T("Import applied"), counts);
        }

        ResultCardTitle.Text = L.T("Result");
        ActionColumn.Header = L.T("Result");
        _rows = result.Entries.Select(e => new PlanRow(
            e.Plan.Step == 0 ? string.Empty : e.Plan.Step.ToString(CultureInfo.CurrentCulture),
            PlanText.Outcome(e.Outcome),
            e.Plan.Type,
            e.Plan.Label,
            string.Join(Environment.NewLine, (e.TargetId is { } id ? [$"ID {id.ToString(CultureInfo.CurrentCulture)}"] : Array.Empty<string>()).Concat(e.Messages)),
            e.Outcome switch
            {
                ApplyOutcome.Created => PlanAction.Create,
                ApplyOutcome.Updated => PlanAction.Update,
                ApplyOutcome.Unchanged => PlanAction.Unchanged,
                ApplyOutcome.Skipped => PlanAction.Skip,
                _ => PlanAction.Error,
            })).ToList();
        ApplyFilter();
    }

    private void SetResult(ImportResult? result)
    {
        _result = result;
        SaveLogButton.Visibility = result is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnSaveLogClick(object sender, RoutedEventArgs e)
    {
        if (_result is not { } result)
        {
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = L.T("Save log"),
            Filter = L.T("JSON files (*.json)|*.json"),
            FileName = ResultLog.SuggestedFileName(_profile.Name, result.StartedAt),
            InitialDirectory = InitialDirectory(),
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            ResultLog.Write(dialog.FileName, result, _profile.Name, Core.AppVersion.Current, _files);
        }
        catch (ExportFileException ex)
        {
            MessageDialog.Show(this, ex.Message, L.T("Log not saved"), StatusKind.Error);
        }
    }

    private void SetPlan(ImportPlan? plan, SchemaCatalog? catalog)
    {
        _plan = plan;
        _catalog = catalog;
        _selection = plan is null ? null : new PlanSelection(plan);
        bool choosing = _selection is { SelectableCount: > 0 };
        SelectColumn.Visibility = choosing ? Visibility.Visible : Visibility.Collapsed;
        SelectionPanel.Visibility = choosing ? Visibility.Visible : Visibility.Collapsed;
        if (choosing)
        {
            ShowSelection(string.Empty);
        }
        else
        {
            SelectionText.Visibility = Visibility.Collapsed;
        }

        UpdateApplyButton();
    }

    private void UpdateApplyButton()
    {
        if (ApplyButton is null)
        {
            return;
        }

        ApplyButton.IsEnabled = _work is null && _plan is { } plan
            && _selection is { Count: > 0 }
            && (!plan.HasErrors || SkipErrorsCheck.IsChecked == true);
    }

    /// <summary>A plan belongs to its source and mode; when they change, it has to be made again.</summary>
    private void OnInputChanged(object sender, RoutedEventArgs e)
    {
        if (_work is null && _plan is not null)
        {
            SetPlan(null, null);
        }
    }

    private void OnSkipErrorsChanged(object sender, RoutedEventArgs e) => UpdateApplyButton();

    private void OnFilterChanged(object sender, SelectionChangedEventArgs e) => ApplyFilter();

    private void ApplyFilter()
    {
        if (EntryGrid is null)
        {
            return;
        }

        EntryGrid.ItemsSource = FilterCombo.SelectedIndex switch
        {
            1 => _rows.Where(r => r.Kind == PlanAction.Error).ToList(),
            2 => _rows,
            _ => _rows.Where(r => r.Kind is PlanAction.Create or PlanAction.Update or PlanAction.Error).ToList(),
        };
    }

    private static bool IsExpected(Exception ex) => ex is NetBoxConnectionException or NetBoxApiException or NetBoxUnsupportedException
        or SchemaException or ExportFileException or ProfileException or Core.Security.SecretProtectionException or IOException
        or UnauthorizedAccessException;

    private async void OnLoadClick(object sender, RoutedEventArgs e) => await LoadAsync();

    /// <summary>Reads the export file or folder in the source field and shows its object types.</summary>
    private async Task LoadAsync()
    {
        if (_work is not null)
        {
            return;
        }

        string source = SourceBox.Text.Trim();
        if (source.Length == 0 || !Path.IsPathFullyQualified(source) || !(File.Exists(source) || Directory.Exists(source)))
        {
            ShowBanner(StatusKind.Warning, PackIconKind.AlertCircle, L.T("Check the source"), L.T("Enter an existing export file or folder with its complete path."));
            return;
        }

        using var cancellation = new CancellationTokenSource();
        _work = cancellation;
        ClearLoaded();
        SetBusy(true);
        ProgressText.Text = L.T("Reading the files …");
        try
        {
            ImportSet set = await Task.Run(() => ImportSource.Load([source]), cancellation.Token);
            _set = set;
            _loadedSource = source;
            ShowTree(set.Objects.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase));
            ResultBanner.Visibility = Visibility.Collapsed;
            SourceInfo.Text = Describe(set);
            ShowTypes();
        }
        catch (OperationCanceledException)
        {
            ShowBanner(StatusKind.Neutral, PackIconKind.CancelOutline, L.T("Cancelled"), L.T("Loading was cancelled."));
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            ShowBanner(StatusKind.Error, PackIconKind.CloseCircle, L.T("Export file not loaded"), ex.Message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Loading the import files failed unexpectedly");
            ShowBanner(StatusKind.Error, PackIconKind.AlertCircle, L.T("Unexpected error"), ex.Message);
        }
        finally
        {
            _work = null;
            SetBusy(false);
            ProgressText.Text = string.Empty;
        }
    }

    private static string Describe(ImportSet set)
    {
        string files = set.Files.Count == 1 ? L.T("1 file") : L.F($"{set.Files.Count:N0} files");
        string sources = string.Join(", ", set.Files
            .Select(f => L.F($"“{f.Header.SourceProfile}” (NetBox {f.Header.SourceNetBoxVersion})"))
            .Distinct(StringComparer.Ordinal));
        string time = set.Files.Count == 1 ? L.F($" on {set.Files[0].Header.ExportedAt.ToLocalTime():g}") : string.Empty;
        return L.F($"{files} with {set.ObjectCount:N0} objects in {set.Objects.Count:N0} object types, exported from {sources}{time}.");
    }

    /// <summary>A changed path no longer matches the loaded files: they and the plan are discarded.</summary>
    private void OnSourceChanged(object sender, TextChangedEventArgs e)
    {
        if (_work is null && _set is not null && !string.Equals(SourceBox.Text.Trim(), _loadedSource, StringComparison.Ordinal))
        {
            ClearLoaded();
        }
    }

    private void ClearLoaded()
    {
        _set = null;
        _loadedSource = null;
        _types = [];
        TypeTree.ItemsSource = null;
        TypeInfo.Text = L.T("No export file loaded yet.");
        SourceInfo.Text = L.T("The loaded object types appear on the left; the target is only changed with “Apply”, and nothing is ever deleted.");
        ClearPlan();
        UpdateTypeButtons();
    }

    private void ClearPlan()
    {
        SetPlan(null, null);
        SetResult(null);
        ResultBanner.Visibility = Visibility.Collapsed;
        WarningList.ItemsSource = null;
        _rows = [];
        _rowsByEntry = [];
        EntryGrid.ItemsSource = null;
        ResultCardTitle.Text = "Plan";
        ActionColumn.Header = L.T("Action");
    }

    /// <summary>The chosen object types changed: the plan no longer matches them.</summary>
    private void OnTypesChanged()
    {
        if (_plan is not null || _result is not null)
        {
            ClearPlan();
        }

        ShowTypes();
    }

    private void ShowTypes()
    {
        List<string> chosen = CheckedTypes();
        int total = _set?.Objects.Count ?? 0;
        int objects = _set is null ? 0 : chosen.Sum(t => _set.Objects[t].Count);
        TypeInfo.Text = _set is null ? L.T("No export file loaded yet.")
            : L.F($"{chosen.Count:N0} of {total:N0} object types selected, {objects:N0} objects. Only selected types are planned.");
        UpdateTypeButtons();
    }

    private void OnTypesAllClick(object sender, RoutedEventArgs e) => SetAllTypes(true);

    private void OnTypesNoneClick(object sender, RoutedEventArgs e) => SetAllTypes(false);

    private void SetAllTypes(bool value)
    {
        if (_work is not null)
        {
            return;
        }

        TypeNode.Check(_types, value && _set is not null ? _set.Objects.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase) : new HashSet<string>());
        OnTypesChanged();
    }

    private void UpdateTypeButtons()
    {
        bool idle = _work is null;
        bool loaded = _set is not null;
        TypesAllButton.IsEnabled = idle && loaded;
        TypesNoneButton.IsEnabled = idle && loaded;
        PlanButton.IsEnabled = idle && loaded && CheckedTypes().Count > 0;
    }

    private List<string> CheckedTypes() => TypeNode.Checked(_types).Select(l => l.Type).ToList();

    /// <summary>Builds the tree of the loaded object types in the chosen layout and checks <paramref name="checkedTypes"/>.</summary>
    private void ShowTree(HashSet<string> checkedTypes)
    {
        if (_set is not { } set)
        {
            return;
        }

        static string Objects(int count) => count == 1 ? L.T("1 object") : L.F($"{count:N0} objects");
        IEnumerable<TypeLeaf> leaves = set.Objects.Select(o => new TypeLeaf(
            o.Key, o.Key[(o.Key.IndexOf('.', StringComparison.Ordinal) + 1)..], Objects(o.Value.Count), Objects(o.Value.Count)));
        _types = TypeNode.Build(leaves, _layout, l => Objects(l.Sum(x => set.Objects[x.Type].Count)), checkedTypes, OnTypesChanged);
        foreach (TypeNode root in _types)
        {
            root.IsExpanded = true;
        }

        TypeTree.ItemsSource = _types;
    }

    /// <summary>Switches between the NetBox menu and the API apps; the checked object types stay checked.</summary>
    private void OnLayoutChanged(object sender, RoutedEventArgs e)
    {
        TreeLayout layout = ApiLayoutRadio.IsChecked == true ? TreeLayout.Api : TreeLayout.Menu;
        if (TypeTree is null || layout == _layout)
        {
            return;
        }

        _layout = layout;
        ShowTree(CheckedTypes().ToHashSet(StringComparer.OrdinalIgnoreCase));
        ExportWindow.SaveLayout(_store, layout);
    }

    private async void OnBrowseFileClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = L.T("Select export file"),
            Filter = L.T("Export files (*.yaml;*.yml;*.json)|*.yaml;*.yml;*.json"),
        };
        if (InitialDirectory() is { } folder)
        {
            dialog.InitialDirectory = folder;
        }

        if (dialog.ShowDialog(this) == true)
        {
            SourceBox.Text = dialog.FileName;
            await LoadAsync();
        }
    }

    private async void OnBrowseFolderClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = L.T("Select a folder with export files") };
        if (InitialDirectory() is { } folder)
        {
            dialog.InitialDirectory = folder;
        }

        if (dialog.ShowDialog(this) == true)
        {
            SourceBox.Text = dialog.FolderName;
            await LoadAsync();
        }
    }

    private string? InitialDirectory()
    {
        string current = SourceBox.Text.Trim();
        if (Path.IsPathFullyQualified(current))
        {
            string? folder = Directory.Exists(current) ? current : Path.GetDirectoryName(current);
            if (folder is not null && Directory.Exists(folder))
            {
                return folder;
            }
        }

        return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => _work?.Cancel();

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void SetBusy(bool busy)
    {
        SourceBox.IsEnabled = !busy;
        LoadButton.IsEnabled = !busy;
        TypeTree.IsEnabled = !busy;
        UpdateTypeButtons();
        UpsertRadio.IsEnabled = !busy;
        CreateOnlyRadio.IsEnabled = !busy;
        UpdateOnlyRadio.IsEnabled = !busy;
        SkipErrorsCheck.IsEnabled = !busy;
        UpdateApplyButton();
        CancelButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        Progress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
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
}
