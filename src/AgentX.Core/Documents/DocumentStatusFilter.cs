namespace AgentX.Core.Documents;

/// <summary>What a list of documents can be narrowed to besides one stored indexing status.</summary>
public static class DocumentStatusFilter
{
    /// <summary>Every document that search does not reach yet: waiting, being read, or failed.</summary>
    public const string NotIndexed = "not-indexed";
}
