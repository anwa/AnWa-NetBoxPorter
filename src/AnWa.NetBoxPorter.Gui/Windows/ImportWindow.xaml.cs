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

/// <summary>One row of the plan table.</summary>
public sealed record PlanRow(string Step, string Action, string Type, string Label, string Details, PlanAction Kind);

/// <summary>
/// Import plan into one profile (the target): source file or folder, mode, and the plan as a table. Reading, schema
/// loading and planning run on the thread pool; the result is shown on the UI thread. Nothing is written to the target.
/// </summary>
public partial class ImportWindow : ChromeWindow
{
    private readonly ConnectionProfile _profile;
    private readonly INetBoxClientFactory _clientFactory;
    private readonly SchemaCache _schemaCache;
    private readonly ILogger _logger;
    private CancellationTokenSource? _work;
    private List<PlanRow> _rows = [];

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
        SetBusy(true);
        ResultBanner.Visibility = Visibility.Collapsed;
        WarningList.ItemsSource = null;
        _rows = [];
        EntryGrid.ItemsSource = null;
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
            (ImportSet set, ImportPlan plan) = await Task.Run(async () =>
            {
                ImportSet input = ImportSource.Load([source]);
                using NetBoxClient client = _clientFactory.Create(_profile);
                SchemaLoadResult loaded = await _schemaCache.LoadAsync(client, refresh: false, cancellation.Token).ConfigureAwait(false);
                ImportPlan planned = await new ImportPlanner(client, loaded.Catalog).PlanAsync(input, mode, progress, cancellation.Token).ConfigureAwait(false);
                return (input, planned);
            }, cancellation.Token);

            ShowPlan(set, plan);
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
        string message = $"{set.ObjectCount:N0} Objekte aus {sources}: {counts}.{deferred} Im Ziel wurde nichts geändert; das Übernehmen folgt in Version 0.5.";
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
            e.Action)).ToList();
        ApplyFilter();
    }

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
