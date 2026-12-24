namespace AgentX.App.Controls;

/// <summary>What an LED says. The colour never carries it alone: a word always stands beside the light.</summary>
public enum LampState
{
    /// <summary>Dark: switched off, empty, or not there yet.</summary>
    Off,

    /// <summary>Green: running, healthy, on.</summary>
    Go,

    /// <summary>Amber: waiting, or worth a look.</summary>
    Hold,

    /// <summary>Red: a fault.</summary>
    NoGo,

    /// <summary>Blue: working on it, or selected.</summary>
    Scope,
}
