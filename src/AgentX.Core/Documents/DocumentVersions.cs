using AgentX.Core.Data.Entities;

namespace AgentX.Core.Documents;

/// <summary>
/// The contents a document had before its file was changed and read again. The other computers of
/// Collaborative Sync may still hold one of them, and recognize a document by its content.
/// </summary>
internal static class DocumentVersions
{
    /// <summary>
    /// How many are remembered. A file in a watch folder can be saved hundreds of times, while each
    /// computer holds only the version it received.
    /// </summary>
    internal const int Limit = 50;

    /// <summary>Sets the content of a document and remembers the one it had.</summary>
    public static void SetContentHash(DocumentEntity document, string contentHash)
    {
        if (document.ContentHash == contentHash)
        {
            return;
        }

        var earlier = EarlierHashesOf(document.EarlierHashes);
        earlier.Remove(contentHash);
        if (!string.IsNullOrWhiteSpace(document.ContentHash))
        {
            earlier.Remove(document.ContentHash);
            earlier.Add(document.ContentHash);
        }

        if (earlier.Count > Limit)
        {
            earlier.RemoveAt(1); // the first is the one most likely to have been sent
        }

        document.ContentHash = contentHash;
        document.EarlierHashes = earlier.Count == 0 ? null : string.Join(',', earlier);
    }

    /// <summary>The earlier contents, oldest first.</summary>
    public static List<string> EarlierHashesOf(string? earlierHashes) =>
        [.. (earlierHashes ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries)];
}
