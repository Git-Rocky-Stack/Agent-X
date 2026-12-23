namespace AgentX.Mobile.Models;

// -- Generic envelope ---------------------------------------------------------

/// <summary>
/// Mirror of the desktop AgentX REST API response envelope.
/// Defined here so the mobile project has no compile-time dependency on
/// AgentX.Core (which targets a Windows-only TFM).
/// </summary>
public sealed class ApiResponse<T>
{
    public bool Success { get; init; }
    public T? Data { get; init; }
    public string? Error { get; init; }
    public DateTime Timestamp { get; init; }
}

// --- Client call results ---

/// <summary>How a call to the desktop API ended.</summary>
public enum ApiStatus
{
    /// <summary>The call succeeded and <see cref="ApiResult{T}.Data"/> holds the payload.</summary>
    Ok,

    /// <summary>The desktop answered 404 (unknown item, or a route this desktop build lacks).</summary>
    NotFound,

    /// <summary>No token was entered yet, so nothing was asked.</summary>
    NotPaired,

    /// <summary>The desktop rejected the bearer token (401/403): mistyped, or regenerated since.</summary>
    Unauthorized,

    /// <summary>No HTTP answer at all: not running, wrong URL, blocked, or timed out.</summary>
    Unreachable,

    /// <summary>The desktop answered with a server error or a response the app cannot read.</summary>
    Error,
}

/// <summary>
/// Result of one desktop API call. Failures are reported as a status plus a user-facing message
/// instead of an empty list, so an unpaired app no longer claims "No documents found".
/// </summary>
public sealed class ApiResult<T>
{
    private ApiResult(ApiStatus status, T? data, string errorMessage)
    {
        Status = status;
        Data = data;
        ErrorMessage = errorMessage;
    }

    public ApiStatus Status { get; }

    /// <summary>The payload; set only when <see cref="IsSuccess"/> is true.</summary>
    public T? Data { get; }

    /// <summary>What to tell the user; empty on success.</summary>
    public string ErrorMessage { get; }

    public bool IsSuccess => Status == ApiStatus.Ok;

    public static ApiResult<T> Ok(T data) => new(ApiStatus.Ok, data, string.Empty);

    public static ApiResult<T> Failure(ApiStatus status, string errorMessage) => new(status, default, errorMessage);
}

// -- Document -----------------------------------------------------------------

/// <summary>
/// A document as returned by GET /api/documents.
/// </summary>
public sealed class DocumentDto
{
    public long Id { get; init; }
    public string FileName { get; init; } = string.Empty;
    public string FileType { get; init; } = string.Empty;
    public long FileSizeBytes { get; init; }
    public DateTime ImportedAt { get; init; }
    public string IndexingStatus { get; init; } = string.Empty;

    // -- What the list shows ----------------------------------------------------

    /// <summary>The state as the desktop app's vault words it.</summary>
    public string StatusText => IndexingStatus switch
    {
        "completed" => "Indexed",
        "processing" => "Processing",
        "failed" => "Failed",
        _ => "Pending",
    };

    public Tone StatusTone => IndexingStatus switch
    {
        "completed" => Tone.Go,
        "failed" => Tone.Fault,
        _ => Tone.Hold,
    };

    /// <summary>State, type, size and import date in one line.</summary>
    public string Facts => $"{StatusText}, {TypeText}, {SizeText}, {DisplayText.Date(ImportedAt)}";

    private string TypeText => FileType.TrimStart('.').ToUpperInvariant();

    private string SizeText => FileSizeBytes switch
    {
        >= 1_073_741_824 => $"{FileSizeBytes / 1_073_741_824.0:F1} GB",
        >= 1_048_576 => $"{FileSizeBytes / 1_048_576.0:F1} MB",
        >= 1_024 => $"{FileSizeBytes / 1_024.0:F1} KB",
        _ => $"{FileSizeBytes} B",
    };
}

// -- Conversation -------------------------------------------------------------

/// <summary>
/// A conversation as returned by GET /api/conversations.
/// </summary>
public sealed class ConversationDto
{
    public long Id { get; init; }
    public string Title { get; init; } = string.Empty;
    public string ModelId { get; init; } = string.Empty;
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
    public int MessageCount { get; init; }
    public long TokensUsed { get; init; }

    /// <summary>Model, message count and age in one line.</summary>
    public string Facts
    {
        get
        {
            var facts = $"Messages: {MessageCount:N0}, {DisplayText.TimeAgo(UpdatedAt)}";
            return ModelName.Length > 0 ? $"{ModelName}, {facts}" : facts;
        }
    }

    /// <summary>The model's name without the provider in front of it.</summary>
    private string ModelName => ModelId[(ModelId.LastIndexOf('/') + 1)..];
}

// -- Collection ----------------------------------------------------------------

/// <summary>
/// A collection as returned by GET /api/collections.
/// </summary>
public sealed class CollectionDto
{
    public long Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? Description { get; init; }
    public int DocumentCount { get; init; }
    public DateTime CreatedAt { get; init; }
}

// -- Search --------------------------------------------------------------------

/// <summary>
/// A single result from POST /api/search.
/// </summary>
public sealed class SearchResultDto
{
    public long DocumentId { get; init; }
    public string FileName { get; init; } = string.Empty;
    public string ChunkContent { get; init; } = string.Empty;
    public float Score { get; init; }

    /// <summary>How well the passage fits the question, out of 100.</summary>
    public string Relevance => $"Relevance: {Math.Clamp((int)MathF.Round(Score * 100), 0, 100)}%";

    /// <summary>The passage with its line breaks and runs of blanks made single spaces; the page cuts it to length.</summary>
    public string Passage => string.Join(' ', ChunkContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}

// -- Health --------------------------------------------------------------------

/// <summary>
/// Response payload from GET /api/health.
/// </summary>
public sealed class HealthDto
{
    public string Status { get; init; } = string.Empty;
    public string Version { get; init; } = string.Empty;
    public string Uptime { get; init; } = string.Empty;
    public long DocumentCount { get; init; }
    public int ConversationCount { get; init; }
}
