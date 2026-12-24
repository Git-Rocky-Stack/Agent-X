using AgentX.Core.Data.Entities;

namespace AgentX.Core.Services.Web.Models;

/// <summary>
/// Outcome of importing one URL of a batch. A batch yields exactly one result per requested
/// URL, in request order, so a document never has to be matched to its URL by position.
/// </summary>
public sealed record WebImportResult
{
    /// <summary>The URL this result belongs to, exactly as it was requested.</summary>
    public required string Url { get; init; }

    /// <summary>The created document, or null when the page was not imported.</summary>
    public DocumentEntity? Document { get; init; }

    /// <summary>Why the page was not imported; null when it was.</summary>
    public WebImportProblem? Problem { get; init; }

    /// <summary>
    /// File name of the document that already has this page's content, when
    /// <see cref="Problem"/> is <see cref="WebImportProblem.AlreadyInVault"/>.
    /// </summary>
    public string? ExistingFileName { get; init; }

    /// <summary>True when a document was created for <see cref="Url"/>.</summary>
    public bool Success => Document is not null;
}
