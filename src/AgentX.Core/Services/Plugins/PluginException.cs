namespace AgentX.Core.Services.Plugins;

/// <summary>Why a plugin was not installed or did not start, where the user can do something about it.</summary>
public enum PluginProblem
{
    /// <summary>The file is not a plugin package, or its manifest is missing or invalid.</summary>
    InvalidPackage,

    /// <summary>The same plugin is installed already. <see cref="PluginException.Subject"/> is its name.</summary>
    AlreadyInstalled,

    /// <summary>The plugin was made for a newer Agent-X. <see cref="PluginException.Subject"/> is the version it needs.</summary>
    NeedsNewerApp,

    /// <summary>The plugin builds on others that are not there. <see cref="PluginException.Subject"/> lists them.</summary>
    NeedsOtherPlugins,
}

/// <summary>An install or a start that stops for a reason the user can do something about.</summary>
public sealed class PluginException : InvalidOperationException
{
    public PluginException(PluginProblem problem, string subject, string message, Exception? inner = null)
        : base(message, inner)
    {
        Problem = problem;
        Subject = subject;
    }

    public PluginProblem Problem { get; }

    /// <summary>What the problem is about: a name, a version or a list, depending on <see cref="Problem"/>.</summary>
    public string Subject { get; }
}
