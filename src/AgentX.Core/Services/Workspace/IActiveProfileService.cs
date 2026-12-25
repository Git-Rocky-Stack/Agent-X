using AgentX.Core.Services.Collections;

namespace AgentX.Core.Services.Workspace;

/// <summary>What the app takes from the workspace profile that is in use.</summary>
/// <param name="Id">The profile.</param>
/// <param name="Name">Its name.</param>
/// <param name="Model">The model it asks for, or null for the one from Settings.</param>
/// <param name="Collections">The collections it names, or null for every document. Some may be deleted since.</param>
public sealed record ProfileInUse(long Id, string Name, string? Model, CollectionSet? Collections);

/// <summary>
/// Puts a workspace profile into use: its model answers, and Ask Your Files and Search start out
/// with its collections. One profile is in use at a time, and Settings stay as they are.
/// </summary>
public interface IActiveProfileService
{
    /// <summary>The profile in use, or null.</summary>
    ProfileInUse? Current { get; }

    /// <summary>Raised when another profile, none, or a changed one is in use. May be raised on any thread.</summary>
    event EventHandler? Changed;

    /// <summary>Uses a profile in place of the one before.</summary>
    /// <exception cref="InvalidOperationException">The profile does not exist.</exception>
    Task UseAsync(long id);

    /// <summary>Uses no profile: the model from Settings answers again.</summary>
    Task StopAsync();

    /// <summary>Uses the profile that is marked for the start of the app, if one is.</summary>
    Task UseDefaultAsync();

    /// <summary>Takes over what was saved in the profile in use, and stops it when it was deleted.</summary>
    Task RefreshAsync();
}
