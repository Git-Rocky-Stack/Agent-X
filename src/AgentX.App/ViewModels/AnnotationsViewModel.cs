using System.Collections.ObjectModel;
using AgentX.Core.Data.Entities;
using AgentX.Core.Services.Annotations;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Sync;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace AgentX.App.ViewModels;

public partial class AnnotationsViewModel : ObservableObject
{
    private readonly IAnnotationService _annotationService;
    private readonly ILocalizationService _localization;
    private readonly ISyncService _sync;

    // -- Page State -------------------------------------------
    /// <summary>What became of the last export, or what could not be read or deleted.</summary>
    [ObservableProperty] private Outcome? _outcome;
    [ObservableProperty] private string _searchQuery = string.Empty;

    // -- Filters ----------------------------------------------
    [ObservableProperty] private string _selectedColorFilter = "All";

    /// <summary>
    /// The colors the list can be filtered by, after the "All" sentinel, each with the number of
    /// annotations that have it.
    /// </summary>
    public IReadOnlyList<FilterChoice> ColorOptions { get; }

    /// <summary>
    /// The colors an annotation can have. This is <see cref="ColorOptions"/> without
    /// the "All" filter sentinel, which is a query term rather than a color and must
    /// never be offered when editing.
    /// </summary>
    public IReadOnlyList<FilterChoice> EditColorOptions { get; }

    // -- Annotation List --------------------------------------
    public ObservableCollection<AnnotationDisplayItem> Annotations { get; } = new();
    [ObservableProperty] private bool _hasAnnotations;

    /// <summary>True when there is nothing to show because of what was searched or filtered for.</summary>
    [ObservableProperty] private bool _hasNoMatch;

    /// <summary>True when nothing has been annotated yet.</summary>
    [ObservableProperty] private bool _isEmpty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExportAnnotationsCommand))]
    private int _totalCount;

    public Func<AnnotationMarkdownExportRequest, Task<AnnotationMarkdownExportResult>>? SaveMarkdownExportAsync { get; set; }

    /// <summary>
    /// Asks the user to confirm a delete and answers true when they do. The page supplies it (a
    /// ContentDialog). While it is unset, Delete deletes nothing.
    /// </summary>
    public Func<ConfirmationRequest, Task<bool>>? ConfirmDestructiveActionAsync { get; set; }

    /// <summary>
    /// Shows an annotation's note and color for editing and answers with both as they are to be
    /// stored, or null when the user cancels. The second argument says why the last attempt was
    /// not saved, null on the first. The page supplies it.
    /// </summary>
    public Func<AnnotationEdit, string?, Task<AnnotationEdit?>>? AskForEditAsync { get; set; }

    public AnnotationsViewModel(
        IAnnotationService annotationService, ILocalizationService localization, ISyncService sync)
    {
        _annotationService = annotationService;
        _sync = sync;
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));

        EditColorOptions = new[] { "yellow", "green", "blue", "red", "purple" }
            .Select(color => new FilterChoice(color, DescribeColor(color)))
            .ToList();
        ColorOptions = EditColorOptions
            .Prepend(new FilterChoice("All", DescribeColor("All")))
            .ToList();
        MarkSelectedColor();
    }

    partial void OnSelectedColorFilterChanged(string value) => MarkSelectedColor();

    private void MarkSelectedColor()
    {
        foreach (var option in ColorOptions)
        {
            option.IsSelected = option.Value == SelectedColorFilter;
        }
    }

    public async Task InitializeAsync()
    {
        await LoadAnnotationsAsync();
        await CountByColorAsync();
    }

    private async Task LoadAnnotationsAsync()
    {
        try
        {
            IReadOnlyList<AnnotationEntity> annotations;

            if (!string.IsNullOrWhiteSpace(SearchQuery))
            {
                annotations = (await _annotationService.SearchAnnotationsAsync(SearchQuery))
                    .Where(annotation => SelectedColorFilter == "All" ||
                        string.Equals(annotation.Color, SelectedColorFilter, StringComparison.OrdinalIgnoreCase))
                    .ToList();
            }
            else if (SelectedColorFilter != "All")
            {
                annotations = await _annotationService.GetAnnotationsByColorAsync(SelectedColorFilter);
            }
            else
            {
                annotations = await _annotationService.GetAllAnnotationsAsync(take: int.MaxValue);
            }

            Annotations.Clear();
            foreach (var a in annotations)
            {
                Annotations.Add(new AnnotationDisplayItem
                {
                    Id = a.Id,
                    DocumentId = a.DocumentId,
                    DocumentName = a.Document?.FileName ?? _localization.GetString("Annot_UnknownDocument"),
                    HighlightedText = a.HighlightedText,
                    NoteText = a.NoteText ?? string.Empty,
                    Color = a.Color,
                    CreatedAt = a.CreatedAt
                });
            }

            TotalCount = await _annotationService.GetAnnotationCountAsync();
            Outcome = null;
            DescribeList();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to load annotations");
            Outcome = Outcome.Failed(_localization.GetString("Annot_LoadFailed"));
        }
    }

    private void DescribeList()
    {
        HasAnnotations = Annotations.Count > 0;
        HasNoMatch = !HasAnnotations && TotalCount > 0;
        IsEmpty = TotalCount == 0;
    }

    private async Task CountByColorAsync()
    {
        try
        {
            var counts = await _annotationService.GetColorDistributionAsync();
            foreach (var option in ColorOptions)
            {
                option.Count = option.Value == "All" ? counts.Values.Sum() : counts.GetValueOrDefault(option.Value);
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to count the annotations by color");
        }
    }

    [RelayCommand]
    private async Task SearchAsync()
    {
        await LoadAnnotationsAsync();
    }

    [RelayCommand]
    private async Task FilterByColorAsync(string color)
    {
        SelectedColorFilter = color;
        await LoadAnnotationsAsync();
    }

    /// <summary>
    /// Has an annotation's note and color edited and stores them. When that fails, what was
    /// written is offered again with the reason instead of being lost.
    /// </summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task EditAnnotationAsync(AnnotationDisplayItem? item)
    {
        if (item is null || AskForEditAsync is null)
        {
            return;
        }

        var edit = new AnnotationEdit(item.NoteText, item.Color);
        string? problem = null;
        while (await AskForEditAsync(edit, problem) is { } changed)
        {
            edit = changed;
            try
            {
                await _annotationService.UpdateAnnotationAsync(item.Id, noteText: edit.NoteText, color: edit.Color);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to update annotation {Id}", item.Id);
                problem = _localization.GetString("Annot_UpdateFailed");
                continue;
            }

            item.NoteText = edit.NoteText;
            item.Color = edit.Color;
            await CountByColorAsync();
            return;
        }
    }

    /// <summary>
    /// Deletes an annotation, its highlight and note, once the user confirms. The document it
    /// belongs to is not changed.
    /// </summary>
    [RelayCommand]
    private async Task DeleteAnnotationAsync(long annotationId)
    {
        var documentName = Annotations.FirstOrDefault(a => a.Id == annotationId)?.DocumentName
            ?? _localization.GetString("Annot_UnknownDocument");
        var confirmed = await new ConfirmationRequest(
            _localization.GetString("Annot_DeleteConfirmTitle"),
            _localization.GetString("Annot_DeleteConfirmMessage", documentName),
            _localization.GetString("Annot_DeleteConfirmButton"),
            _localization.GetString("Annot_ConfirmCancelButton"))
            .WithNote(await SyncDeletionNote.ForAsync(_sync, _localization, DeletedKinds.Annotation, annotationId))
            .IsConfirmedByAsync(ConfirmDestructiveActionAsync);
        if (!confirmed)
        {
            Log.Information("Delete of annotation {Id} was not confirmed", annotationId);
            return;
        }

        try
        {
            await _annotationService.DeleteAnnotationAsync(annotationId);
            var item = Annotations.FirstOrDefault(a => a.Id == annotationId);
            if (item is not null)
            {
                Annotations.Remove(item);
            }
            TotalCount--;
            DescribeList();
            await CountByColorAsync();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to delete annotation {Id}", annotationId);
            Outcome = Outcome.Failed(_localization.GetString("Annot_DeleteFailed"));
        }
    }

    private bool CanExport() => TotalCount > 0;

    [RelayCommand(CanExecute = nameof(CanExport))]
    private async Task ExportAnnotationsAsync()
    {
        if (SaveMarkdownExportAsync is null)
        {
            return;
        }

        Outcome = null;
        try
        {
            var markdown = await _annotationService.ExportAnnotationsAsMarkdownAsync();
            var result = await SaveMarkdownExportAsync(new AnnotationMarkdownExportRequest(
                CreateSuggestedExportFileName(),
                markdown));

            if (!result.IsSaved)
            {
                return;
            }

            var fileName = string.IsNullOrWhiteSpace(result.FilePath)
                ? _localization.GetString("Annot_MarkdownFile")
                : Path.GetFileName(result.FilePath);
            Outcome = Outcome.Done(_localization.GetString("Annot_Exported", TotalCount, fileName));
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to export annotations");
            Outcome = Outcome.Failed(_localization.GetString("Annot_ExportFailed"));
        }
    }

    private static string CreateSuggestedExportFileName()
    {
        return $"agent-x-annotations-{DateTime.Now:yyyyMMdd-HHmmss}.md";
    }

    /// <summary>
    /// The name shown for an annotation color, or for the "All" filter, in the user's language.
    /// Annotations keep the English color words they are stored and exported with; a color this
    /// page does not know is shown as it is stored.
    /// </summary>
    internal string DescribeColor(string color) => color.ToLowerInvariant() switch
    {
        "all" => _localization.GetString("Annot_ColorAll"),
        "yellow" => _localization.GetString("Annot_ColorYellow"),
        "green" => _localization.GetString("Annot_ColorGreen"),
        "blue" => _localization.GetString("Annot_ColorBlue"),
        "red" => _localization.GetString("Annot_ColorRed"),
        "purple" => _localization.GetString("Annot_ColorPurple"),
        _ => color,
    };
}

/// <summary>The part of an annotation the user can change.</summary>
public sealed record AnnotationEdit(string NoteText, string Color);

public sealed record AnnotationMarkdownExportRequest(string SuggestedFileName, string Markdown);

public sealed record AnnotationMarkdownExportResult(bool IsSaved, string? FilePath)
{
    public static AnnotationMarkdownExportResult Saved(string filePath) => new(true, filePath);
    public static AnnotationMarkdownExportResult Cancelled() => new(false, null);
}

public partial class AnnotationDisplayItem : ObservableObject
{
    [ObservableProperty] private long _id;
    [ObservableProperty] private long _documentId;
    [ObservableProperty] private string _documentName = string.Empty;
    [ObservableProperty] private string _highlightedText = string.Empty;
    [ObservableProperty] private string _noteText = string.Empty;
    [ObservableProperty] private string _color = "yellow";
    [ObservableProperty] private DateTime _createdAt;
}
