namespace AgentX.Core.Services.Web.Models;

/// <summary>
/// Why something on the web was not imported, told apart as far as the reader can act on it.
/// The exact reason stands in the log.
/// </summary>
public enum WebImportProblem
{
    Other,

    /// <summary>The text is not an absolute HTTP or HTTPS address.</summary>
    InvalidAddress,

    NotFound,

    /// <summary>The site refused access; the page may need a sign-in.</summary>
    AccessRefused,

    /// <summary>The site answered with an error of its own.</summary>
    SiteError,

    Unreachable,

    TooSlow,

    TooLarge,

    /// <summary>A public site pointed to this computer or a private network.</summary>
    PrivateAddress,

    /// <summary>The page holds no article text.</summary>
    NothingToRead,

    /// <summary>The video has no captions.</summary>
    NoTranscript,

    /// <summary>The address holds no feed or no sitemap.</summary>
    UnexpectedFormat,

    AlreadyInVault,

    CollectionMissing,
}
