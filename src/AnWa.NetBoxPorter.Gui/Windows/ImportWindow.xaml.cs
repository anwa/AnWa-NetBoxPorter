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
/// Import into one profile (the target): source file or folder, mode, the plan as a table, and "Übernehmen" to apply
/// it. Reading, schema loading, planning and applying run on the thread pool; results are shown on the UI thread.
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

    public ImportWindow(ConnectionProfile profile, INetBoxClientFactory clientFactory, SchemaCache schemaCache, ILogger logger)
    {
        _profile = profile;
        _clientFactory = clientFactory;
        _schemaCache = schemaCache;
        _logger = logger;
        InitializeComponent();
        Title = $"Import nach „{profile.Name}“";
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

        string source = SourceBox.Text.Trim();
        if (source.Length == 0 || !Path.IsPathFullyQualified(source) || !(File.Exists(source) || Directory.Exists(source)))
        {
            ShowBanner(StatusKind.Warning, PackIconKind.AlertCircle, "Quelle prüfen", "Eine vorhandene Exportdatei oder einen Ordner mit vollständigem Pfad angeben.");
            return;
        }

        ImportMode mode = Mode;
        using var cancellation = new CancellationTokenSource();
        _work = cancellation;
        SetPlan(null, null);
        SetResult(null);
        SetBusy(true);
        ResultBanner.Visibility = Visibility.Collapsed;
        WarningList.ItemsSource = null;
        _rows = [];
        EntryGrid.ItemsSource = null;
        ResultCardTitle.Text = "Plan";
        ActionColumn.Header = "Aktion";
        ProgressText.Text = "Dateien werden gelesen …";

        // Progress<T> is created on the UI thread and posts its reports back to it.
        var progress = new Progress<ImportProgress>(p => ProgressText.Text = p.Phase switch
        {
            ImportPhase.Lookup => $"{p.Done}/{p.Total} im Ziel gesucht: {p.Type}",
            ImportPhase.Keys => $"Schlüssel für {p.Total:N0} Objekte im Ziel",
            _ => $"Plan für {p.Total:N0} Objekte",
        });

        try
        {
            (ImportSet set, ImportPlan plan, SchemaCatalog catalog) = await Task.Run(async () =>
            {
                ImportSet input = ImportSource.Load([source]);
                using NetBoxClient client = _clientFactory.Create(_profile);
                SchemaLoadResult loaded = await _schemaCache.LoadAsync(client, refresh: false, cancellation.Token).ConfigureAwait(false);
                ImportPlan planned = await new ImportPlanner(client, loaded.Catalog).PlanAsync(input, mode, progress, cancellation.Token).ConfigureAwait(false);
                return (input, planned, loaded.Catalog);
            }, cancellation.Token);

            ShowPlan(set, plan);
            _files = set.Files;
            SetPlan(plan, catalog);
        }
        catch (OperationCanceledException)
        {
            ShowBanner(StatusKind.Neutral, PackIconKind.CancelOutline, "Abgebrochen", "Der Plan wurde abgebrochen.");
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            ShowBanner(StatusKind.Error, PackIconKind.CloseCircle, "Plan nicht erstellt", ex.Message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Import planning failed unexpectedly");
            ShowBanner(StatusKind.Error, PackIconKind.AlertCircle, "Unerwarteter Fehler", ex.Message);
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
        string counts = $"{plan.Count(PlanAction.Create):N0} neu, {plan.Count(PlanAction.Update):N0} geändert, "
            + $"{plan.Count(PlanAction.Unchanged):N0} unverändert, {plan.Count(PlanAction.Skip):N0} übersprungen, {plan.Count(PlanAction.Error):N0} Fehler";
        string deferred = plan.DeferredCount == 0 ? string.Empty
            : $" {plan.DeferredCount:N0} {(plan.DeferredCount == 1 ? "Objekt bekommt" : "Objekte bekommen")} Verweise in einem zweiten Schritt.";
        string sources = string.Join(", ", set.Files.Select(f => f.Header.SourceProfile).Distinct(StringComparer.Ordinal));
        string next = plan.Count(PlanAction.Create) + plan.Count(PlanAction.Update) == 0 ? " Es gibt nichts zu übernehmen."
            : plan.HasErrors ? " Übernehmen ist erst möglich, wenn die Fehler behoben sind oder die fehlerfreien Objekte übernommen werden sollen."
            : " Im Ziel wurde noch nichts geändert.";
        string message = $"{set.ObjectCount:N0} Objekte aus {sources}: {counts}.{deferred}{next}";
        if (plan.HasErrors)
        {
            ShowBanner(StatusKind.Error, PackIconKind.CloseCircle, "Plan mit Fehlern", message);
        }
        else
        {
            ShowBanner(plan.Warnings.Count == 0 ? StatusKind.Ok : StatusKind.Warning, PackIconKind.CheckCircle, "Plan erstellt", message);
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
            : selected ? $" {changed.Count - 1:N0} weitere Objekte, die „{entry.Label}“ braucht, wurden mit ausgewählt."
            : $" {changed.Count - 1:N0} weitere Objekte, die „{entry.Label}“ brauchen, wurden mit abgewählt.";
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

        SelectionText.Text = $"{_selection.Count:N0} von {_selection.SelectableCount:N0} Objekten ausgewählt: "
            + $"{_selection.CountOf(PlanAction.Create):N0} anlegen, {_selection.CountOf(PlanAction.Update):N0} ändern. "
            + "Neue Objekte werden immer mit den neuen Objekten übernommen, auf die sie verweisen." + extra;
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
        string errors = plan.HasErrors ? $" {plan.Count(PlanAction.Error):N0} Objekte mit Fehlern werden ausgelassen." : string.Empty;
        int left = selection.SelectableCount - selection.Count;
        string unselected = left == 0 ? string.Empty : $" {left:N0} nicht ausgewählte Objekte werden übersprungen.";
        if (!MessageDialog.Confirm(this,
                $"{selection.CountOf(PlanAction.Create):N0} Objekte anlegen und {selection.CountOf(PlanAction.Update):N0} ändern in „{_profile.Name}“?{unselected}{errors}",
                "Import übernehmen", "Übernehmen", "Abbrechen", StatusKind.Warning))
        {
            return;
        }

        using var cancellation = new CancellationTokenSource();
        _work = cancellation;
        SetPlan(null, null);
        SetBusy(true);
        ProgressText.Text = "Import läuft …";
        var progress = new Progress<ApplyProgress>(p => ProgressText.Text = $"Schritt {p.Step}: {p.Done + 1:N0}/{p.Total:N0} {p.Type}");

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
            ShowBanner(StatusKind.Error, PackIconKind.CloseCircle, "Import nicht ausgeführt", ex.Message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Import failed unexpectedly");
            ShowBanner(StatusKind.Error, PackIconKind.AlertCircle, "Unerwarteter Fehler", ex.Message);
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
        string counts = $"{result.Count(ApplyOutcome.Created):N0} angelegt, {result.Count(ApplyOutcome.Updated):N0} geändert, "
            + $"{result.Count(ApplyOutcome.Failed):N0} fehlgeschlagen, {result.Count(ApplyOutcome.NotRun):N0} nicht ausgeführt. {PlanText.Requests(result)}";
        if (result.AbortReason is { } reason)
        {
            ShowBanner(StatusKind.Error, PackIconKind.CloseCircle, "Import vorzeitig beendet", $"{reason} {counts}");
        }
        else if (result.Cancelled)
        {
            ShowBanner(StatusKind.Warning, PackIconKind.CancelOutline, "Import abgebrochen", counts);
        }
        else if (result.HasFailures)
        {
            ShowBanner(StatusKind.Error, PackIconKind.CloseCircle, "Import mit Fehlern", counts);
        }
        else
        {
            ShowBanner(StatusKind.Ok, PackIconKind.CheckCircle, "Import übernommen", counts);
        }

        ResultCardTitle.Text = "Ergebnis";
        ActionColumn.Header = "Ergebnis";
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
            Title = "Protokoll speichern",
            Filter = "JSON-Dateien (*.json)|*.json",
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
            MessageDialog.Show(this, ex.Message, "Protokoll nicht gespeichert", StatusKind.Error);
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

    private void OnBrowseFileClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Exportdatei auswählen",
            Filter = "Exportdateien (*.yaml;*.yml;*.json)|*.yaml;*.yml;*.json",
        };
        if (InitialDirectory() is { } folder)
        {
            dialog.InitialDirectory = folder;
        }

        if (dialog.ShowDialog(this) == true)
        {
            SourceBox.Text = dialog.FileName;
        }
    }

    private void OnBrowseFolderClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Ordner mit Exportdateien auswählen" };
        if (InitialDirectory() is { } folder)
        {
            dialog.InitialDirectory = folder;
        }

        if (dialog.ShowDialog(this) == true)
        {
            SourceBox.Text = dialog.FolderName;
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
        PlanButton.IsEnabled = !busy;
        SourceBox.IsEnabled = !busy;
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
