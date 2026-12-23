using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using AgentX.App.Helpers;
using AgentX.Core.Data.Entities;
using AgentX.Core.Helpers;
using AgentX.Core.Services.Intelligence;
using AgentX.Core.Services.Intelligence.Models;
using AgentX.Core.Services.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace AgentX.App.ViewModels;

// ===========================================================================
// DIGEST VIEW MODEL
//
// Manages the weekly digest report page. Loads existing reports, generates
// new ones on demand, and presents parsed report data for display.
// ===========================================================================

public partial class DigestViewModel : ObservableObject
{
    private readonly IDigestService _digestService;
    private readonly ILocalizationService _localization;

    // -- Page State ---------------------------------------------
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isGenerating;
    [ObservableProperty] private DigestReportDisplay? _currentReport;
    [ObservableProperty] private bool _hasReport;
    [ObservableProperty] private string _statusMessage = string.Empty;

    // -- Report History ----------------------------------------
    public ObservableCollection<DigestReportDisplay> ReportHistory { get; } = new();

    public DigestViewModel(IDigestService digestService, ILocalizationService localization)
    {
        _digestService = digestService ?? throw new ArgumentNullException(nameof(digestService));
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
    }

    // ===============================================================
    // INITIALIZATION
    // ===============================================================

    public async Task InitializeAsync()
    {
        IsLoading = true;
        StatusMessage = _localization.GetString("Digest_LoadingReports");
        try
        {
            var latest = await _digestService.GetLatestReportAsync();
            var history = await _digestService.GetReportHistoryAsync(10);
            ReportHistory.Clear();
            foreach (var report in history)
            {
                ReportHistory.Add(MapToDisplay(report));
            }

            if (latest is null)
            {
                StatusMessage = _localization.GetString("Digest_NoReportsYetGenerateOne");
                return;
            }

            // The open report is the one in the history, so the list can mark it.
            Show(ReportHistory.FirstOrDefault(report => report.Id == latest.Id) ?? MapToDisplay(latest));

            if (!latest.IsRead)
            {
                await _digestService.MarkAsReadAsync(latest.Id);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to load digest reports");
            StatusMessage = _localization.GetString("Digest_LoadReportsFailed");
        }
        finally
        {
            IsLoading = false;
        }
    }

    // ===============================================================
    // COMMANDS
    // ===============================================================

    /// <summary>
    /// Generates a new weekly digest report covering the past 7 days.
    /// </summary>
    [RelayCommand]
    private async Task GenerateDigestAsync()
    {
        IsGenerating = true;
        StatusMessage = _localization.GetString("Digest_GeneratingDigest");

        try
        {
            var report = await _digestService.GenerateDigestAsync();
            var display = MapToDisplay(report);
            ReportHistory.Insert(0, display);
            Show(display);
            Log.Information("Digest report generated via UI");
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to generate digest");
            StatusMessage = _localization.GetString("Digest_GenerateDigestFailed");
        }
        finally
        {
            IsGenerating = false;
        }
    }

    /// <summary>
    /// Selects a report from the history list for viewing.
    /// </summary>
    [RelayCommand]
    private void SelectReport(DigestReportDisplay? report)
    {
        if (report is not null)
        {
            Show(report);
        }
    }

    /// <summary>Opens a report and says when it was made.</summary>
    private void Show(DigestReportDisplay report)
    {
        CurrentReport = report;
        HasReport = true;
        StatusMessage = _localization.GetString("Digest_GeneratedAt", report.GeneratedAt);
    }

    // ===============================================================
    // MAPPING
    // ===============================================================

    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private DigestReportDisplay MapToDisplay(DigestReportEntity entity)
    {
        var start = entity.PeriodStart.ToLocalTime();
        var end = entity.PeriodEnd.ToLocalTime();

        // The date patterns are in the resources, so each language orders the date and
        // time its own way (en-US: "MMM d, yyyy 'at' h:mm tt").
        return new DigestReportDisplay
        {
            Id = entity.Id,
            GeneratedAt = _localization.GetString("Digest_GeneratedAtFormat", entity.GeneratedAt.ToLocalTime()),
            Period = _localization.GetString("Digest_PeriodFormat", start, end),
            ShortPeriod = _localization.GetString("Digest_ShortPeriodFormat", start, end),
            NewDocuments = Figures.Grouped(entity.NewDocumentsCount),
            NewConversations = Figures.Grouped(entity.NewConversationsCount),
            Searches = Figures.Grouped(entity.TotalSearches),
            Tokens = Figures.Grouped(entity.TotalTokensUsed),
            StorageAdded = FormatHelper.FormatBytes(entity.StorageDeltaBytes),
            TopSearches = Rows<DigestSearchTrend>(entity.Id, entity.TopSearchesJson, search => search.Query),
            TopCollections = Rows<DigestCollectionTrend>(entity.Id, entity.TopCollectionsJson, collection => collection.Name),
            FileTypes = Rows<DigestFileTypeTrend>(
                entity.Id, entity.FileTypeBreakdownJson, type => type.Type.TrimStart('.').ToUpperInvariant()),
            Conversations = Stored<StoredConversation>(entity.Id, entity.HighlightsJson)
                .Select(conversation => new DigestConversationRow(
                    conversation.Title,
                    Figures.Grouped(conversation.MessageCount),
                    Figures.Grouped(conversation.TokensUsed)))
                .ToList()
        };
    }

    private List<DigestRow> Rows<TTrend>(long reportId, string? json, Func<TTrend, string> name)
        where TTrend : DigestTrendItem =>
        Stored<TTrend>(reportId, json)
            .Select(trend => new DigestRow(name(trend), Figures.Grouped(trend.Count), Change(trend)))
            .ToList();

    /// <summary>What changed since the period before; empty when there was nothing then to compare with.</summary>
    private string Change(DigestTrendItem trend)
    {
        if (trend.PreviousCount == 0)
        {
            return string.Empty;
        }

        return trend.DeltaCount == 0
            ? _localization.GetString("Digest_TrendFlat")
            : _localization.GetString("Digest_TrendChange", trend.DeltaCount.ToString("+#;-#", CultureInfo.CurrentCulture));
    }

    /// <summary>Reads one list of a stored report. A list that cannot be read is left out; the rest is still shown.</summary>
    private static List<T> Stored<T>(long reportId, string? json)
    {
        if (string.IsNullOrEmpty(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<T>>(json, _jsonOptions) ?? [];
        }
        catch (JsonException ex)
        {
            Log.Warning(ex, "Could not read the {List} of digest report {ReportId}", typeof(T).Name, reportId);
            return [];
        }
    }

    /// <summary>A conversation as DigestService stores it in a report.</summary>
    private sealed record StoredConversation(string Title, int MessageCount, int TokensUsed);
}

/// <summary>A digest report as the page shows it: every figure and date already in the reader's language.</summary>
public sealed class DigestReportDisplay
{
    public required long Id { get; init; }
    public required string GeneratedAt { get; init; }

    /// <summary>The period the report covers, with the year.</summary>
    public required string Period { get; init; }

    /// <summary>The period the report covers, without the year.</summary>
    public required string ShortPeriod { get; init; }

    public required string NewDocuments { get; init; }
    public required string NewConversations { get; init; }
    public required string Searches { get; init; }
    public required string Tokens { get; init; }
    public required string StorageAdded { get; init; }

    public required IReadOnlyList<DigestRow> TopSearches { get; init; }
    public required IReadOnlyList<DigestRow> TopCollections { get; init; }
    public required IReadOnlyList<DigestRow> FileTypes { get; init; }
    public required IReadOnlyList<DigestConversationRow> Conversations { get; init; }

    /// <summary>What a screen reader says for the report's row in the history.</summary>
    public override string ToString() => ShortPeriod;
}

/// <summary>One counted thing in a report, and how the count changed since the period before.</summary>
public sealed record DigestRow(string Name, string Count, string Change);

/// <summary>One of the period's most active conversations.</summary>
public sealed record DigestConversationRow(string Title, string Messages, string Tokens);
