using CommunityToolkit.Mvvm.ComponentModel;

namespace AgentX.App.ViewModels.Sync;

// =============================================================================
// SYNC LOG DISPLAY ITEM
//
// Observable presentation wrapper around SyncLogEntity for the sync history
// list. DirectionDisplay and StatusText are computed from the observable fields
// so they update automatically when Direction or IsSuccess change. The texts
// shown for the direction and status are the labels the view model supplies
// in the user's language; Direction keeps the stored token.
// =============================================================================

/// <summary>
/// Presentation model for a single entry in the sync history list.
/// Maps raw <see cref="AgentX.Core.Data.Entities.SyncLogEntity"/> fields to
/// display-ready strings.
/// </summary>
public partial class SyncLogDisplayItem : ObservableObject
{
    [ObservableProperty] private long _id;
    [ObservableProperty] private string _direction = string.Empty;
    [ObservableProperty] private int _changesApplied;
    [ObservableProperty] private int _conflictsDetected;
    [ObservableProperty] private bool _isSuccess;
    [ObservableProperty] private string _syncedAtFormatted = string.Empty;
    [ObservableProperty] private string _durationFormatted = string.Empty;
    [ObservableProperty] private string? _errorMessage;
    [ObservableProperty] private bool _isFocused;

    /// <summary>
    /// Full formatted timestamp for display, e.g. "Mar 7, 2026 3:45 PM".
    /// Populated by MapToDisplayItem from the raw SyncLogEntity.SyncedAt value.
    /// </summary>
    [ObservableProperty] private string _syncedAtFull = string.Empty;

    /// <summary>Direction badge text for an export pass, in the user's language.</summary>
    public string ExportLabel { get; init; } = string.Empty;

    /// <summary>Direction badge text for an import pass, in the user's language.</summary>
    public string ImportLabel { get; init; } = string.Empty;

    /// <summary>Status text for a pass that succeeded, in the user's language.</summary>
    public string SuccessLabel { get; init; } = string.Empty;

    /// <summary>Status text for a pass that failed, in the user's language.</summary>
    public string FailedLabel { get; init; } = string.Empty;

    // -- Existing Computed Properties ------------------------------------------

    // -- Properties Required by SyncSettingsPage.xaml DataTemplate -------------

    /// <summary>The status word the lamp beside the entry is lit by, whatever the language.</summary>
    public string StatusTone => IsSuccess ? "success" : "failed";

    /// <summary>
    /// Human-readable direction label: <see cref="ExportLabel"/> or <see cref="ImportLabel"/>.
    /// </summary>
    public string DirectionDisplay => Direction.Equals("export", StringComparison.OrdinalIgnoreCase)
        ? ExportLabel
        : ImportLabel;

    /// <summary>
    /// Mixed-case status text: <see cref="SuccessLabel"/> or <see cref="FailedLabel"/>.
    /// </summary>
    public string StatusText => IsSuccess ? SuccessLabel : FailedLabel;

    /// <summary>
    /// True when one or more conflicts were detected during this sync pass.
    /// Controls visibility of the conflicts indicator in the DataTemplate.
    /// </summary>
    public bool HasConflicts => ConflictsDetected > 0;

    /// <summary>
    /// True when an error message is present.
    /// Controls visibility of the error text block in the DataTemplate.
    /// </summary>
    public bool HasErrorMessage => !string.IsNullOrEmpty(ErrorMessage);
}
