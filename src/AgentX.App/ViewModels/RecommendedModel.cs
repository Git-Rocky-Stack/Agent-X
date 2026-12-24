using System.Collections.ObjectModel;
using AgentX.Core.AI.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AgentX.App.ViewModels;

/// <summary>A model of the Ollama library the Hardware Advisor can offer.</summary>
public sealed partial class RecommendedModel : ObservableObject
{
    /// <param name="name">Its name and tag in the library.</param>
    /// <param name="sizeBytes">The size of the download, as the library's manifest gives it.</param>
    /// <param name="description">What it is good for.</param>
    /// <param name="download">Its download, shown in its row.</param>
    public RecommendedModel(string name, long sizeBytes, string description, ModelDownload download)
    {
        Name = name;
        SizeBytes = sizeBytes;
        Description = description;
        Download = download;
    }

    public string Name { get; }
    public long SizeBytes { get; }
    public string Size => AiModel.FormatSize(SizeBytes);
    public string Description { get; }
    public ModelDownload Download { get; }

    [ObservableProperty] private bool _isInstalled;

    /// <summary>False while another provider than Ollama is active: it could not download the model.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(InstallCommand))]
    private bool _canInstall;

    [RelayCommand(CanExecute = nameof(CanInstall))]
    private async Task InstallAsync()
    {
        if (!await Download.RunAsync(Name)) return;

        // The lamp that takes the key's place says it.
        Download.Outcome = null;
        IsInstalled = true;
    }

    /// <summary>What a screen reader calls the row.</summary>
    public override string ToString() => Name;
}

/// <summary>The recommended models for one purpose.</summary>
public sealed class RecommendedModelGroup
{
    private readonly int _most;
    private readonly RecommendedModel[] _all;

    /// <param name="title">The heading above the group.</param>
    /// <param name="most">How many of them are shown at a time.</param>
    /// <param name="largestFirst">Everything the group can offer.</param>
    public RecommendedModelGroup(string title, int most, params RecommendedModel[] largestFirst)
    {
        Title = title;
        _most = most;
        _all = largestFirst;
    }

    public string Title { get; }

    /// <summary>What fits, the largest first.</summary>
    public ObservableCollection<RecommendedModel> Models { get; } = new();

    public IReadOnlyList<RecommendedModel> All => _all;

    /// <summary>
    /// Offers the largest models the hardware holds, or the smallest there is when it holds none.
    /// A model that is just being downloaded stays.
    /// </summary>
    public void OfferFor(HardwareCapability hardware)
    {
        var fitting = _all
            .Where(model => model.Download.IsRunning || hardware.Holds(model.SizeBytes))
            .Take(_most)
            .DefaultIfEmpty(_all[^1])
            .ToList();

        Models.Clear();
        foreach (var model in fitting) Models.Add(model);
    }

    public override string ToString() => Title;
}
