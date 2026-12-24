using AgentX.Core.Data.Entities;
using AgentX.Core.Helpers;
using AgentX.Core.Services.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AgentX.App.ViewModels;

/// <summary>
/// One document as a row of a list, and as the open one in the vault's preview. The same object
/// stands for the document as long as it is on the page: what changes in the vault (indexing ends,
/// a title is written, the list is read again) is shown on it with <see cref="Show"/>, so the row,
/// its place and the open preview stay.
/// </summary>
public sealed partial class DocumentDisplayItem : ObservableObject
{
    /// <summary>
    /// Words the status in the user's language. The vault sets it on every row it
    /// builds; without it <see cref="IndexingStatusLabel"/> shows the raw status.
    /// </summary>
    public ILocalizationService? Localization { get; init; }

    public long Id { get; init; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TitleLine))]
    [NotifyPropertyChangedFor(nameof(DetailLine))]
    [NotifyPropertyChangedFor(nameof(SpokenName))]
    private string _fileName = string.Empty;

    [ObservableProperty]
    private string _filePath = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FileTypeLabel))]
    private string _fileType = string.Empty;

    [ObservableProperty]
    private string _fileSizeFormatted = string.Empty;

    [ObservableProperty]
    private string _importedAtFormatted = string.Empty;

    [ObservableProperty]
    private int _chunkCount;

    [ObservableProperty]
    private int _pageCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WordCountFormatted))]
    private long _wordCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IndexingStatusLabel))]
    [NotifyPropertyChangedFor(nameof(SpokenName))]
    [NotifyPropertyChangedFor(nameof(HasIndexingFailureReason))]
    [NotifyPropertyChangedFor(nameof(IndexingFailureReason))]
    [NotifyPropertyChangedFor(nameof(DetailLine))]
    private string _indexingStatus = "pending";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIndexingFailureReason))]
    [NotifyPropertyChangedFor(nameof(IndexingFailureReason))]
    [NotifyPropertyChangedFor(nameof(DetailLine))]
    private string? _indexingError;

    [ObservableProperty]
    private string? _summary;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TitleLine))]
    [NotifyPropertyChangedFor(nameof(DetailLine))]
    private string? _extractedTitle;

    /// <summary>True while the model is writing this document's title.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TitleLine))]
    [NotifyPropertyChangedFor(nameof(DetailLine))]
    private bool _isWritingTitle;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TagsText))]
    private IReadOnlyList<string> _tags = [];

    /// <summary>Checked while several documents are being selected.</summary>
    [ObservableProperty]
    private bool _isSelected;

    /// <summary>True while this document is the one in the preview.</summary>
    [ObservableProperty]
    private bool _isOpen;

    /// <summary>What brought the document up, when another page asked for it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFocusedSourceLabel))]
    private string _focusedSourceLabel = string.Empty;

    public bool HasFocusedSourceLabel => !string.IsNullOrWhiteSpace(FocusedSourceLabel);

    public string FileTypeLabel => FileTypeHelper.GetLabel(FileType);

    /// <summary>The document's tags on one line.</summary>
    public string TagsText => string.Join(", ", Tags);

    /// <summary>Word count, shortened from a thousand on ("12.8K").</summary>
    public string WordCountFormatted => WordCount switch
    {
        < 1_000 => $"{WordCount}",
        _ => $"{WordCount / 1_000.0:F1}K"
    };

    /// <summary>What the status lamp says.</summary>
    public string IndexingStatusLabel => Localization is not { } localization
        ? IndexingStatus
        : IndexingStatus switch
        {
            "completed" => localization.GetString("Vault_StatusIndexed"),
            "processing" => localization.GetString("Vault_StatusProcessing"),
            "pending" => localization.GetString("Vault_StatusPending"),
            "failed" => localization.GetString("Vault_StatusFailed"),
            _ => IndexingStatus
        };

    /// <summary>
    /// True while the document is marked failed and the pipeline stored why. The status lamp
    /// only says "Failed"; the row and the preview show this reason with it.
    /// </summary>
    public bool HasIndexingFailureReason =>
        IndexingStatus == "failed" && !string.IsNullOrWhiteSpace(IndexingError);

    /// <summary>Why indexing failed, while <see cref="HasIndexingFailureReason"/>; empty otherwise.</summary>
    public string IndexingFailureReason => HasIndexingFailureReason ? IndexingError!.Trim() : string.Empty;

    /// <summary>
    /// The document's title, or that one is being written. Empty when it only repeats the file name.
    /// </summary>
    public string TitleLine
    {
        get
        {
            if (IsWritingTitle && Localization is not null)
            {
                return Localization.GetString("Vault_WritingTitle");
            }

            var title = ExtractedTitle?.Trim() ?? string.Empty;
            return RepeatsTheFileName(title) ? string.Empty : title;
        }
    }

    /// <summary>
    /// The one line below the file name in a list: why indexing failed, or else the title. Empty
    /// when there is nothing to add to the name.
    /// </summary>
    public string DetailLine => HasIndexingFailureReason && !IsWritingTitle ? IndexingFailureReason : TitleLine;

    /// <summary>What a screen reader says for the row.</summary>
    public string SpokenName => $"{FileName}, {IndexingStatusLabel}";

    /// <summary>Brings the row up to date with the stored document. Its tags are stored apart.</summary>
    public void Show(DocumentEntity document)
    {
        FileName = document.FileName;
        FilePath = document.FilePath;
        FileType = document.FileType;
        FileSizeFormatted = FormatHelper.FormatBytes(document.FileSizeBytes);
        ImportedAtFormatted = FormatHelper.TimeAgoWithMonths(document.ImportedAt);
        ChunkCount = document.ChunkCount;
        WordCount = document.WordCount;
        PageCount = document.PageCount;
        IndexingStatus = document.IndexingStatus;
        IndexingError = document.IndexingError;
        Summary = document.Summary;
        ExtractedTitle = document.ExtractedTitle;
    }

    public override string ToString() => FileName;

    private bool RepeatsTheFileName(string title) =>
        string.Equals(title, FileName, StringComparison.OrdinalIgnoreCase)
        || string.Equals(title, Path.GetFileNameWithoutExtension(FileName), StringComparison.OrdinalIgnoreCase);
}
