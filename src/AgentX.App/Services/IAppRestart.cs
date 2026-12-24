namespace AgentX.App.Services;

/// <summary>
/// Ends Agent-X and starts it again. Closing the window only hides it in the notification area, so
/// a page that asks for a restart offers it with a key of its own.
/// </summary>
public interface IAppRestart
{
    /// <summary>
    /// Stops the services as a normal exit does and starts Agent-X again. Work that is still
    /// running ends, and what was typed and not saved is lost.
    /// </summary>
    Task RestartAsync();
}
