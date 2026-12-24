namespace AgentX.Core.AI;

/// <summary>
/// Counts with <see cref="TokenEstimator"/>, the estimate the context window is planned with too.
/// </summary>
public sealed class TokenCounter : ITokenCounter
{
    /// <inheritdoc />
    public int CountTokens(string text) =>
        string.IsNullOrWhiteSpace(text) ? 0 : TokenEstimator.Estimate(text);
}
