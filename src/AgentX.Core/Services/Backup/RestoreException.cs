using AgentX.Core.Services.Backup.Models;

namespace AgentX.Core.Services.Backup;

/// <summary>A restore that stops for a reason the user can do something about.</summary>
internal sealed class RestoreException : InvalidOperationException
{
    public RestoreException(RestoreProblem problem, string message, Exception? inner = null)
        : base(message, inner) => Problem = problem;

    public RestoreProblem Problem { get; }

    /// <summary>Where the previous database was kept, for <see cref="RestoreProblem.PreviousDatabaseNotPutBack"/>.</summary>
    public string? PreviousDatabasePath { get; init; }
}
