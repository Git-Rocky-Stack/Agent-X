using AgentX.Core.Services.Export;
using AgentX.Core.Services.Export.Models;
using AgentX.Core.Services.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using Serilog;

namespace AgentX.App.ViewModels;

/// <summary>
/// Writes conversations and collections to files: the export dialog's choices and what came of
/// them. The Chat and Collections pages use it without the dialog for what they save in one go.
/// </summary>
public partial class ExportViewModel : ObservableObject
{
    private readonly IExportService _exportService;
    private readonly ILocalizationService _localization;

    [ObservableProperty] private ExportFormat _selectedFormat = ExportFormat.Markdown;

    /// <summary>The structure of a Markdown export; no other format has one.</summary>
    [ObservableProperty] private ExportTemplateId? _selectedTemplate;

    [ObservableProperty] private bool _includeCitations = true;
    [ObservableProperty] private bool _includeMetadata = true;
    [ObservableProperty] private bool _includeTimestamps = true;
    [ObservableProperty] private bool _includeModelInfo;

    /// <summary>What was saved or copied; empty when nothing was.</summary>
    [ObservableProperty] private string _resultMessage = string.Empty;

    /// <summary>Why nothing was saved or copied; empty when it worked.</summary>
    [ObservableProperty] private string _errorMessage = string.Empty;

    /// <summary>The file the last export wrote; null after a failure or a copy.</summary>
    [ObservableProperty] private string? _lastExportPath;

    public ExportViewModel(IExportService exportService, ILocalizationService localization)
    {
        _exportService = exportService;
        _localization = localization;
    }

    /// <summary>Saves one conversation as chosen in the dialog.</summary>
    public async Task ExportConversationAsync(long conversationId)
    {
        var path = await ExportAsync(
            options => _exportService.ExportConversationAsync(conversationId, options, CancellationToken.None));
        if (path is not null)
        {
            ResultMessage = _localization.GetString("Export_ExportedTo", Path.GetFileName(path));
        }
    }

    /// <summary>Saves several conversations in one file.</summary>
    /// <returns>The file, or null when nothing was saved; <see cref="ErrorMessage"/> then says so.</returns>
    public Task<string?> ExportConversationsAsync(IReadOnlyList<long> conversationIds) =>
        ExportAsync(options =>
        {
            options.Title = _localization.GetString("Export_AllConversationsTitle");
            return _exportService.ExportConversationsAsync(conversationIds, options, CancellationToken.None);
        });

    /// <summary>Saves what is known about a collection and its documents.</summary>
    /// <returns>The file's name with its folder, or that nothing was saved.</returns>
    public async Task<Outcome> ExportCollectionAsync(long collectionId)
    {
        var path = await ExportAsync(
            options => _exportService.ExportCollectionAsync(collectionId, options, CancellationToken.None));
        return path is null
            ? Outcome.Failed(ErrorMessage)
            : Outcome.Done(
                _localization.GetString("Export_ExportedTo", Path.GetFileName(path)),
                Path.GetDirectoryName(path) ?? string.Empty);
    }

    /// <summary>Puts a conversation on the clipboard as Markdown.</summary>
    public async Task CopyConversationAsync(long conversationId)
    {
        ClearOutcome();
        try
        {
            var markdown = await _exportService.FormatConversationAsMarkdownAsync(conversationId, IncludeMetadata);
            if (string.IsNullOrEmpty(markdown))
            {
                // Nothing was formatted: say so rather than report a copy that did not happen
                ErrorMessage = _localization.GetString("Export_CopyFailedNotFound");
                return;
            }

            var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
            package.SetText(markdown);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
            ResultMessage = _localization.GetString("Export_CopiedAsMarkdown");
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Conversation {Id} could not be copied as Markdown", conversationId);
            ErrorMessage = _localization.GetString("Export_CopyFailed");
        }
    }

    private async Task<string?> ExportAsync(Func<ExportOptions, Task<ExportResult>> export)
    {
        ClearOutcome();
        try
        {
            var result = await export(new ExportOptions
            {
                Format = SelectedFormat,
                TemplateId = SelectedFormat is ExportFormat.Markdown ? SelectedTemplate : null,
                IncludeCitations = IncludeCitations,
                IncludeMetadata = IncludeMetadata,
                IncludeTimestamps = IncludeTimestamps,
                IncludeModelInfo = IncludeModelInfo
            });
            if (result.Success)
            {
                LastExportPath = result.FilePath;
                return result.FilePath;
            }

            Log.Warning("Nothing was exported: {Reason}", result.ErrorMessage);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Nothing was exported");
        }

        ErrorMessage = _localization.GetString("Export_Failed");
        return null;
    }

    private void ClearOutcome()
    {
        ResultMessage = string.Empty;
        ErrorMessage = string.Empty;
        LastExportPath = null;
    }
}
