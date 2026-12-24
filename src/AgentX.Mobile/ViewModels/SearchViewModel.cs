using System.Collections.ObjectModel;
using AgentX.Mobile.Models;
using AgentX.Mobile.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AgentX.Mobile.ViewModels;

/// <summary>Finds passages of the indexed documents that mean the same as a question.</summary>
public sealed partial class SearchViewModel(AgentXApiClient api) : ObservableObject
{
    private const int MostResults = 20;

    public ObservableCollection<SearchResultDto> Results { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SearchCommand))]
    private string _query = string.Empty;

    [ObservableProperty]
    private Notice? _notice;

    /// <summary>What the page is for, until the first search.</summary>
    [ObservableProperty]
    private bool _isIntroduced = true;

    private bool CanSearch => !string.IsNullOrWhiteSpace(Query);

    /// <summary>Runs one search at a time: the command is off while it does.</summary>
    [RelayCommand(CanExecute = nameof(CanSearch))]
    private async Task SearchAsync(CancellationToken ct)
    {
        IsIntroduced = false;
        Results.Clear();
        Notice = Notice.Working("Searching");

        try
        {
            var result = await api.SearchAsync(Query.Trim(), MostResults, ct: ct);
            if (!result.IsSuccess)
            {
                Notice = Notice.Of(result.Status, result.ErrorMessage);
                return;
            }

            foreach (var passage in result.Data!)
                Results.Add(passage);

            Notice = Results.Count > 0
                ? Notice.Done($"Passages: {Results.Count}")
                : new Notice(Tone.Off, "No passage fits this question. Try different words.");
        }
        catch (OperationCanceledException)
        {
            Notice = null;
        }
    }
}
