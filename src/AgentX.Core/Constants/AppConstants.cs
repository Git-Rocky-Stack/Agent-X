namespace AgentX.Core.Constants;

/// <summary>
/// Centralized application constants. Replaces scattered magic numbers
/// throughout services and ViewModels with named, documented values.
/// </summary>
public static class AppConstants
{
    // -- Indexing ----------------------------------------------------
    public const int EmbeddingBatchSize = 16;

    // -- Document Processing -----------------------------------------
    public const int MaxDocumentCharsForSummary = 8000;
    public const int MaxTranslationChars = 4000;
    public const int MaxContentPreviewChars = 100;

    // -- Security ----------------------------------------------------
    // Legacy PBKDF2 count: V1/V2 backup archives and sync packages do not record it in their
    // format, so it can never change for them.
    public const int Pbkdf2Iterations = 100_000;

    // PBKDF2-HMAC-SHA256 count for new (V3) backup archives, which store it in their header.
    // Matches the database passphrase key (OWASP 2023 guidance).
    public const int BackupPbkdf2Iterations = 600_000;

    // -- Network -----------------------------------------------------
    public static readonly TimeSpan DefaultHttpTimeout = TimeSpan.FromSeconds(15);

    // -- Plugin ------------------------------------------------------
    public const int MaxPluginReadmeBytes = 10_240; // 10 KB

    // -- Duplicate Detection -----------------------------------------
    public const int MaxNearDuplicateScanDocuments = 500;

    // -- Conversation ------------------------------------------------
    public const int ContextWindowTokenReserve = 1024;
    public const int MaxConversationSummarySourceChars = 12_000;
    public const int MaxConversationSummaryTailChars = 6_000;
    public const int MaxConversationSummaryPreviewChars = 220;
    public const int MaxConversationSummaryKeyPoints = 5;

    // -- Timeouts --------------------------------------------------
    public static readonly TimeSpan OllamaCheckTimeout = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan OpenAiCheckTimeout = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan AnthropicCheckTimeout = TimeSpan.FromSeconds(10);

    /// <summary>How long a cloud model may take until its answer begins.</summary>
    public static readonly TimeSpan StreamingResponseTimeout = TimeSpan.FromMinutes(5);

    /// <summary>
    /// How long a model on this computer may take until its answer begins: a large one is first
    /// read from disk, and without a graphics card a long prompt takes minutes.
    /// </summary>
    public static readonly TimeSpan LocalModelResponseTimeout = TimeSpan.FromMinutes(15);

    public static readonly TimeSpan ModelDownloadTimeout = TimeSpan.FromHours(2);

    // -- Batch & Buffer --------------------------------------------
    public const int FileStreamBufferSize = 81920;
    public const int ResponseBuilderCapacity = 1024;

    // -- AI & Inference --------------------------------------------
    public const int DefaultContextWindow = 8192;
    public const int ChatDefaultContextWindow = 4096;
    public const int CharsPerToken = 4;
    public const int MessageOverheadTokens = 4;
    public const int MaxContextWindowCap = 131072;
    public const int MinPreservedMessages = 4;
    public const int HydeMaxTokens = 512;
    public const int CompressionMaxTokens = 512;
    public const int RerankerMaxTokens = 256;
    public const int MultiQueryMaxTokens = 256;
    public const int DefaultModelParamCountMillions = 3000;
    // Token window of the built-in embedder (context, batch and micro-batch alike). Covers the
    // default 768-token chunks with room for denser scripts; longer inputs are truncated.
    public const int EmbeddingContextSize = 1024;

    // -- Cryptography ----------------------------------------------
    public const int AesKeyBytes = 32;
    public const int GcmNonceBytes = 12;
    public const int GcmTagBytes = 16;
    public const int PbkdfSaltBytes = 16;
    public const int AesKeySizeBits = 256;
    public const int AesBlockSizeBits = 128;
    public const int IvSizeBytes = 16;

    // -- Validation ------------------------------------------------
    public const int MinEncryptionKeyLength = 8;
    public const int MinSyncIntervalMinutes = 1;
    public const int MaxSyncIntervalMinutes = 1440;
    public const int MaxTokensLimit = 128_000;
    public const int MaxContextWindowLimit = 1_048_576;
    public const int MaxChunkSize = 8192;
}
