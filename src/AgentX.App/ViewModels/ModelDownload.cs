using AgentX.App.Helpers;
using AgentX.Core.AI;
using AgentX.Core.AI.Models;
using AgentX.Core.Services.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace AgentX.App.ViewModels;

/// <summary>
/// The download of a model through the active provider: how far it is, the way to stop it and how
/// it ended. <c>ModelDownloadPanel</c> shows it, below a field or in a row of a list.
/// </summary>
public sealed partial class ModelDownload : ObservableObject, IDisposable
{
    private readonly IModelManager _modelManager;
    private readonly ILocalizationService _localization;
    private CancellationTokenSource? _stop;

    public ModelDownload(IModelManager modelManager, ILocalizationService localization)
    {
        _modelManager = modelManager;
        _localization = localization;
    }

    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private string _modelName = string.Empty;
    [ObservableProperty] private double _percent;
    [ObservableProperty] private string _status = string.Empty;

    /// <summary>How the last download ended.</summary>
    [ObservableProperty] private Outcome? _outcome;

    /// <summary>Downloads the model. True when it is installed afterwards.</summary>
    public async Task<bool> RunAsync(string modelName)
    {
        if (IsRunning) return false;

        Log.Information("Downloading model {ModelName}", modelName);
        IsRunning = true;
        ModelName = modelName;
        Percent = 0;
        Status = _localization.GetString("ModelMgr_PreparingDownload", modelName);
        Outcome = null;
        _stop = new CancellationTokenSource();

        try
        {
            await _modelManager.PullModelAsync(modelName, new Progress<ModelDownloadProgress>(Show), _stop.Token);
            Outcome = Outcome.Done(_localization.GetString("ModelMgr_Downloaded", modelName));
            return true;
        }
        catch (OperationCanceledException)
        {
            Outcome = Outcome.Stopped(_localization.GetString("ModelMgr_DownloadCancelled"));
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Model {ModelName} was not downloaded", modelName);
            Outcome = Outcome.Failed(_localization.GetString("ModelMgr_DownloadFailed", modelName));
        }
        finally
        {
            IsRunning = false;
            _stop.Dispose();
            _stop = null;
        }

        return false;
    }

    [RelayCommand]
    private void Cancel() => _stop?.Cancel();

    /// <summary>A model comes in several files, each counted from the start.</summary>
    private void Show(ModelDownloadProgress progress)
    {
        if (progress.TotalBytes > 0)
        {
            Status = _localization.GetString(
                "ModelMgr_DownloadedSoFar",
                AiModel.FormatSize(progress.CompletedBytes),
                AiModel.FormatSize(progress.TotalBytes),
                Figures.Percent(progress.PercentComplete));
        }
        else if (Percent > 0)
        {
            // Before the first file there is nothing to count; after the last one they are checked.
            Status = _localization.GetString("ModelMgr_CheckingDownload");
        }

        Percent = progress.PercentComplete;
    }

    public void Dispose() => _stop?.Cancel();
}
