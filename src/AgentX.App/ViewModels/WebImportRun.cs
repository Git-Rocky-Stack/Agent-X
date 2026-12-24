using CommunityToolkit.Mvvm.ComponentModel;

namespace AgentX.App.ViewModels;

/// <summary>
/// The work started from one of the keys on the Web Import page, shown beside that key: what it is
/// doing, how far it has come, and how it ended.
/// </summary>
public sealed partial class WebImportRun : ObservableObject
{
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private Outcome? _outcome;

    /// <summary>True while pages are being imported, whose number is known.</summary>
    [ObservableProperty] private bool _isCounting;
    [ObservableProperty] private int _done;
    [ObservableProperty] private int _total;

    /// <summary>The count under the bar, in words.</summary>
    [ObservableProperty] private string _progressText = string.Empty;
}
