namespace AgentX.Core.AI.Models;

public class AiModel
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string ProviderId { get; set; } = string.Empty;
    public string Family { get; set; } = string.Empty;
    public bool IsAvailable { get; set; } = true;
    public long SizeBytes { get; set; }
    public string QuantizationLevel { get; set; } = string.Empty;
    public int ParameterCount { get; set; }
    public int ContextLength { get; set; }
    public DateTime ModifiedAt { get; set; }
    public string Digest { get; set; } = string.Empty;

    public string SizeFormatted => FormatSize(SizeBytes);

    /// <summary>A model's size in the decimal units its publishers and the Ollama library use.</summary>
    public static string FormatSize(long bytes) => bytes < 1_000_000_000
        ? $"{bytes / 1_000_000.0:F0} MB"
        : $"{bytes / 1_000_000_000.0:F1} GB";

    /// <summary>
    /// True when <paramref name="name"/> names this model. Ollama lists a model with its tag,
    /// "llama3.2:latest", and accepts it without, so settings may hold either form.
    /// </summary>
    public bool IsNamed(string? name) => IsSameName(Id, name);

    /// <inheritdoc cref="IsNamed"/>
    public static bool IsSameName(string id, string? name) =>
        string.Equals(id, name, StringComparison.OrdinalIgnoreCase)
        || (!string.IsNullOrEmpty(name) && string.Equals(id, name + ":latest", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The model turns text into vectors for search and cannot answer a message. Read from its
    /// name; Ollama does not say.
    /// </summary>
    public bool IsForEmbeddings => IsEmbeddingName(Name);

    /// <inheritdoc cref="IsForEmbeddings"/>
    public static bool IsEmbeddingName(string name) =>
        Array.Exists(EmbeddingNameParts, part => name.Contains(part, StringComparison.OrdinalIgnoreCase));

    private static readonly string[] EmbeddingNameParts = ["embed", "minilm", "nomic", "bge"];

    /// <summary>What a list shows and a screen reader says for this model.</summary>
    public override string ToString() => Name;
}

public class ModelDownloadProgress
{
    public string ModelId { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public long CompletedBytes { get; set; }
    public long TotalBytes { get; set; }
    public double PercentComplete => TotalBytes > 0 ? (double)CompletedBytes / TotalBytes * 100.0 : 0;
}

public class ChatMessage
{
    public string Role { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Tool calls made by the assistant in this message (for role="assistant").
    /// </summary>
    public List<ToolCall>? ToolCalls { get; set; }

    /// <summary>
    /// The ID of the tool call this message is responding to (for role="tool").
    /// </summary>
    public string? ToolCallId { get; set; }

    /// <summary>
    /// Creates a user message.
    /// </summary>
    public static ChatMessage User(string content) =>
        new() { Role = "user", Content = content };

    /// <summary>
    /// Creates an assistant message.
    /// </summary>
    public static ChatMessage Assistant(string content) =>
        new() { Role = "assistant", Content = content };

    /// <summary>
    /// Creates an assistant message with tool calls.
    /// </summary>
    public static ChatMessage AssistantWithTools(List<ToolCall> toolCalls) =>
        new() { Role = "assistant", ToolCalls = toolCalls };

    /// <summary>
    /// Creates a system message.
    /// </summary>
    public static ChatMessage System(string content) =>
        new() { Role = "system", Content = content };

    /// <summary>
    /// Creates a tool result message.
    /// </summary>
    public static ChatMessage ToolResult(string toolCallId, string content) =>
        new() { Role = "tool", Content = content, ToolCallId = toolCallId };
}
