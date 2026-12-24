using System.Collections.ObjectModel;
using AgentX.Mobile.Models;
using AgentX.Mobile.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AgentX.Mobile.ViewModels;

/// <summary>A list read from the desktop app: its items, or a plain sentence on why there are none.</summary>
public abstract partial class ListViewModel<T>(AgentXApiClient api) : ObservableObject
{
    private int? _readFrom;

    public ObservableCollection<T> Items { get; } = [];

    [ObservableProperty]
    private Notice? _notice;

    /// <summary>The list was read and holds nothing. Never true for a list that could not be read.</summary>
    [ObservableProperty]
    private bool _isEmpty;

    /// <summary>The list could not be read, so the connection is what to look at.</summary>
    [ObservableProperty]
    private bool _needsConnection;

    protected AgentXApiClient Api { get; } = api;

    /// <summary>Reads the list when the page opens: the first time, after a failure and after a change of connection.</summary>
    public Task LoadIfNeededAsync() =>
        _readFrom == Api.ConnectionVersion && Items.Count > 0 ? Task.CompletedTask : LoadCommand.ExecuteAsync(null);

    protected abstract Task<ApiResult<IReadOnlyList<T>>> ReadAsync(CancellationToken ct);

    [RelayCommand]
    private async Task LoadAsync(CancellationToken ct)
    {
        IsEmpty = false;
        NeedsConnection = false;
        Notice = Notice.Working("Reading the list");
        var connection = Api.ConnectionVersion;

        try
        {
            var result = await ReadAsync(ct);
            if (!result.IsSuccess)
            {
                Notice = Notice.Of(result.Status, result.ErrorMessage);
                NeedsConnection = result.Status is ApiStatus.NotPaired or ApiStatus.Unauthorized or ApiStatus.Unreachable;
                return;
            }

            Items.Clear();
            foreach (var item in result.Data!)
                Items.Add(item);

            _readFrom = connection;
            IsEmpty = Items.Count == 0;
            Notice = null;
        }
        catch (OperationCanceledException)
        {
            Notice = null;
        }
    }
}
