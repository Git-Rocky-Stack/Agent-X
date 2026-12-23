namespace AgentX.Mobile.Models;

/// <summary>What an LED shows. A dark lamp means switched off or not there yet.</summary>
public enum Tone
{
    Off,

    /// <summary>Working or healthy: green.</summary>
    Go,

    /// <summary>Waiting, busy or partly done: amber.</summary>
    Hold,

    /// <summary>A fault: red.</summary>
    Fault,
}

/// <summary>What a page is doing or how it ended: the color of its LED and one or two plain sentences.</summary>
public sealed record Notice(Tone Tone, string Text)
{
    public static Notice Working(string text) => new(Tone.Hold, text);

    public static Notice Done(string text) => new(Tone.Go, text);

    public static Notice Fault(string text) => new(Tone.Fault, text);

    /// <summary>A call that brought nothing. A phone that was never connected is not at fault: its lamp is dark.</summary>
    public static Notice Of(ApiStatus status, string text) => status == ApiStatus.NotPaired ? new(Tone.Off, text) : Fault(text);
}
