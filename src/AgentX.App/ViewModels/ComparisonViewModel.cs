using System.Collections.ObjectModel;
using System.ComponentModel;
using AgentX.Core.Data.Entities;
using AgentX.Core.Documents;
using AgentX.Core.Helpers;
using AgentX.Core.Services.Intelligence;
using AgentX.Core.Services.Intelligence.Models;
using AgentX.Core.Services.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace AgentX.App.ViewModels;

public partial class ComparisonViewModel : ObservableObject
{
    private readonly IComparisonService _comparisonService;
    private readonly IDocumentService _documentService;
    private readonly ILocalizationService _localization;

    // -- Page State -------------------------------------------
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(CompareDocumentsCommand))]
    private bool _isComparing;

    /// <summary>Where the comparison is and how it ended. A finished one is its report.</summary>
    [ObservableProperty] private Outcome? _compareOutcome;

    /// <summary>How the last export ended.</summary>
    [ObservableProperty] private Outcome? _exportOutcome;

    /// <summary>True when the vault was read and holds no documents.</summary>
    [ObservableProperty] private bool _hasNoDocuments;

    // -- Document Selection -----------------------------------
    public ObservableCollection<DocumentSelectItem> AvailableDocuments { get; } = new();
    public ObservableCollection<DocumentSelectItem> SelectedDocuments { get; } = new();

    /// <summary>
    /// The documents on show: the chosen ones, then those whose name holds the filter. The order is
    /// set when the filter changes, so a document does not move from under the pointer that ticks it.
    /// </summary>
    public ObservableCollection<DocumentSelectItem> ShownDocuments { get; } = new();
    [ObservableProperty] private string _documentFilter = string.Empty;

    /// <summary>True when no document has the filter in its name.</summary>
    [ObservableProperty] private bool _hasNoMatch;

    [ObservableProperty] private string _focusQuery = string.Empty;

    /// <summary>
    /// The detail level choices. The combo shows each one's translated name and the comparison
    /// is sent its value ("summary" or "detailed").
    /// </summary>
    public IReadOnlyList<ComparisonDetailLevelOption> DetailLevels { get; }

    [ObservableProperty] private ComparisonDetailLevelOption? _detailLevel;

    // -- Report Results ---------------------------------------
    [ObservableProperty] private bool _hasReport;
    [ObservableProperty] private string _reportSummary = string.Empty;
    public ObservableCollection<string> Similarities { get; } = new();
    public ObservableCollection<string> Differences { get; } = new();
    public ObservableCollection<string> Contradictions { get; } = new();
    public ObservableCollection<UniquePointGroup> UniquePoints { get; } = new();
    [ObservableProperty] private long _reportTokensUsed;
    [ObservableProperty] private string _reportDuration = string.Empty;

    private ComparisonReport? _currentReport;
    private CancellationTokenSource? _compareCts;

    /// <summary>
    /// Saves an exported report (the page shows a file save picker) and returns where it was
    /// saved.
    /// </summary>
    public Func<ComparisonReportExportRequest, Task<ComparisonReportExportResult>>? SaveReportExportAsync { get; set; }

    public ComparisonViewModel(
        IComparisonService comparisonService,
        IDocumentService documentService,
        ILocalizationService localization)
    {
        _comparisonService = comparisonService;
        _documentService = documentService;
        _localization = localization;

        DetailLevels =
        [
            new ComparisonDetailLevelOption("summary", _localization.GetString("Comp_DetailLevelSummary")),
            new ComparisonDetailLevelOption("detailed", _localization.GetString("Comp_DetailLevelDetailed"))
        ];
        DetailLevel = DetailLevels[1];
    }

    /// <summary>Lists the documents. Those that were chosen on an earlier visit stay chosen.</summary>
    public async Task InitializeAsync()
    {
        IsLoading = true;
        try
        {
            var chosen = SelectedDocuments.Select(document => document.Id).ToHashSet();
            var docs = await _documentService.GetAllDocumentsAsync();
            ResetAvailableDocuments();
            AvailableDocuments.Clear();
            foreach (var doc in docs)
            {
                var item = new DocumentSelectItem
                {
                    Id = doc.Id,
                    FileName = doc.FileName,
                    IsSelected = chosen.Contains(doc.Id)
                };

                item.PropertyChanged += OnDocumentSelectionChanged;
                AvailableDocuments.Add(item);
            }

            SyncSelectedDocuments();
            ShowDocuments();
            HasNoDocuments = AvailableDocuments.Count == 0;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to load documents for comparison");
            HasNoDocuments = false;
            CompareOutcome = Outcome.Failed(_localization.GetString("Comp_LoadDocumentsFailed"));
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>A comparison takes two documents.</summary>
    private bool CanCompareDocuments => SelectedDocuments.Count >= 2 && !IsComparing;

    [RelayCommand(CanExecute = nameof(CanCompareDocuments))]
    private async Task CompareDocumentsAsync()
    {
        IsComparing = true;
        HasReport = false;
        ExportOutcome = null;
        CompareOutcome = Outcome.Working(_localization.GetString("Comp_Comparing"));
        _compareCts = new CancellationTokenSource();

        try
        {
            var docIds = SelectedDocuments.Select(d => d.Id).ToList();
            var options = new ComparisonOptions
            {
                FocusQuery = string.IsNullOrWhiteSpace(FocusQuery) ? null : FocusQuery,
                DetailLevel = DetailLevel?.Value ?? "detailed"
            };

            // Posted, so a late step must not overwrite how the comparison ended.
            var progress = new Progress<ComparisonProgress>(step =>
            {
                if (IsComparing)
                    CompareOutcome = Outcome.Working(Describe(step));
            });

            var report = await _comparisonService.CompareDocumentsAsync(
                docIds, options, progress, _compareCts.Token);

            _currentReport = report;
            ReportSummary = report.Summary;
            ReportTokensUsed = report.TotalTokensUsed;
            ReportDuration = FormatHelper.FormatDuration(report.DurationMs);

            Similarities.Clear();
            foreach (var s in report.Similarities) Similarities.Add(s);

            Differences.Clear();
            foreach (var d in report.Differences) Differences.Add(d);

            Contradictions.Clear();
            foreach (var c in report.Contradictions) Contradictions.Add(c);

            UniquePoints.Clear();
            foreach (var kvp in report.UniquePoints.Where(points => points.Value.Count > 0))
            {
                UniquePoints.Add(new UniquePointGroup
                {
                    DocumentName = kvp.Key,
                    Points = new ObservableCollection<string>(kvp.Value)
                });
            }

            HasReport = true;
            CompareOutcome = null;
        }
        catch (OperationCanceledException)
        {
            CompareOutcome = Outcome.Stopped(_localization.GetString("Comp_ComparisonCancelled"));
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Document comparison failed");
            CompareOutcome = Outcome.Failed(_localization.GetString("Comp_ComparisonFailed"));
        }
        finally
        {
            IsComparing = false;
            _compareCts?.Dispose();
            _compareCts = null;
        }
    }

    private string Describe(ComparisonProgress step) =>
        step.ReadingDocument is { } name
            ? _localization.GetString("Comp_Reading", name)
            : _localization.GetString("Comp_Comparing");

    [RelayCommand]
    private async Task ExportReportAsync()
    {
        if (_currentReport is null || SaveReportExportAsync is null) return;

        ExportOutcome = null;
        try
        {
            var markdown = await _comparisonService.ExportComparisonAsMarkdownAsync(_currentReport);
            var result = await SaveReportExportAsync(new ComparisonReportExportRequest(
                $"agent-x-comparison-{DateTime.Now:yyyyMMdd-HHmmss}.md",
                markdown));

            if (result.IsSaved)
            {
                ExportOutcome = Outcome.Done(_localization.GetString("Comp_ReportSaved"), result.FilePath ?? string.Empty);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to export comparison report");
            ExportOutcome = Outcome.Failed(_localization.GetString("Export_Failed"));
        }
    }

    [RelayCommand]
    private void CancelComparison()
    {
        _compareCts?.Cancel();
    }

    private void OnDocumentSelectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DocumentSelectItem.IsSelected))
        {
            SyncSelectedDocuments();
        }
    }

    partial void OnDocumentFilterChanged(string value) => ShowDocuments();

    private void ShowDocuments()
    {
        var filter = DocumentFilter.Trim();
        var matches = AvailableDocuments
            .Where(item => item.FileName.Contains(filter, StringComparison.CurrentCultureIgnoreCase))
            .ToList();

        ShownDocuments.Clear();
        foreach (var item in SelectedDocuments.Concat(matches.Where(item => !item.IsSelected)))
        {
            ShownDocuments.Add(item);
        }

        HasNoMatch = AvailableDocuments.Count > 0 && matches.Count == 0;
    }

    private void SyncSelectedDocuments()
    {
        SelectedDocuments.Clear();
        foreach (var item in AvailableDocuments.Where(item => item.IsSelected))
        {
            SelectedDocuments.Add(item);
        }

        CompareDocumentsCommand.NotifyCanExecuteChanged();
    }

    private void ResetAvailableDocuments()
    {
        foreach (var item in AvailableDocuments)
        {
            item.PropertyChanged -= OnDocumentSelectionChanged;
        }
    }
}

/// <summary>A comparison report to save: the suggested file name and the Markdown text.</summary>
public sealed record ComparisonReportExportRequest(string SuggestedFileName, string Markdown);

/// <summary>A detail level choice: the value the comparison is sent and the name shown for it.</summary>
public sealed record ComparisonDetailLevelOption(string Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>Where an exported comparison report was saved, or that the save was cancelled.</summary>
public sealed record ComparisonReportExportResult(bool IsSaved, string? FilePath)
{
    public static ComparisonReportExportResult Saved(string filePath) => new(true, filePath);
    public static ComparisonReportExportResult Cancelled() => new(false, null);
}

public partial class DocumentSelectItem : ObservableObject
{
    [ObservableProperty] private long _id;
    [ObservableProperty] private string _fileName = string.Empty;
    [ObservableProperty] private bool _isSelected;
}

public partial class UniquePointGroup : ObservableObject
{
    [ObservableProperty] private string _documentName = string.Empty;
    public ObservableCollection<string> Points { get; set; } = new();
}
