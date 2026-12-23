using CommunityToolkit.Mvvm.ComponentModel;

namespace AgentX.App.ViewModels.Sync;

/// <summary>A sync pass that ran, as the history lists it. The texts are in the user's language.</summary>
public sealed partial class SyncHistoryItem : ObservableObject
{
    public long Id { get; init; }

    public bool IsSuccess { get; init; }

    /// <summary>The status word the lamp beside the entry is lit by, whatever the language.</summary>
    public string StatusTone => IsSuccess ? "success" : "failed";

    public string StatusText { get; init; } = string.Empty;

    /// <summary>Whether the pass sent changes or received them.</summary>
    public string DirectionText { get; init; } = string.Empty;

    public int ChangesApplied { get; init; }

    public int ConflictsDetected { get; init; }

    public bool HasConflicts => ConflictsDetected > 0;

    /// <summary>How long ago the pass ran; <see cref="SyncedAt"/> has the date and time.</summary>
    public string SyncedAgo { get; init; } = string.Empty;

    public string SyncedAt { get; init; } = string.Empty;

    public string Duration { get; init; } = string.Empty;

    /// <summary>What the service recorded about a pass that failed, in English, or empty.</summary>
    public string ErrorMessage { get; init; } = string.Empty;

    /// <summary>True for the entry the user opened from Operations.</summary>
    [ObservableProperty] private bool _isFocused;
}
