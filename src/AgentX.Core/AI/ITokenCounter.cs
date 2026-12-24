namespace AgentX.Core.AI;

/// <summary>Estimates how many tokens a text takes, for the size of a chunk.</summary>
public interface ITokenCounter
{
    /// <summary>The estimated number of tokens in <paramref name="text"/>; 0 when it is blank.</summary>
    int CountTokens(string text);
}
