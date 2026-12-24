namespace AgentX.Core.Services.Chat;

using AgentX.Core.Data.Entities;

/// <summary>
/// Lists the system prompts the user can choose from, counts their use and seeds the built-in ones.
/// </summary>
public interface ISystemPromptService
{
    /// <summary>
    /// Returns all prompts: favorites first, then the most used.
    /// </summary>
    Task<IReadOnlyList<SystemPromptEntity>> GetAllPromptsAsync();

    /// <summary>
    /// Increments the usage counter for a prompt.
    /// </summary>
    Task IncrementUsageAsync(long id);

    /// <summary>
    /// Seeds the database with built-in prompts if they do not already exist.
    /// Should be called once during application startup.
    /// </summary>
    Task SeedBuiltInPromptsAsync();
}
