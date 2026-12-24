namespace AgentX.App.ViewModels;

/// <summary>How far an action is and how it ended, in the user's language. Shown by Controls/OutcomeNote beside the key that started it.</summary>
/// <param name="Status">A state token such as "completed" (see StatusToneResolver).</param>
/// <param name="Text">What happened, in a few words; for a failure also what to do.</param>
/// <param name="Detail">What else is worth knowing, in a sentence, or empty.</param>
public sealed record Outcome(string Status, string Text, string Detail = "")
{
    private const string DoneStatus = "completed";
    private const string FailedStatus = "failed";
    private const string WorkingStatus = "running";

    public bool IsDone => Status == DoneStatus;

    public bool IsFailure => Status == FailedStatus;

    public bool IsWorking => Status == WorkingStatus;

    public static Outcome Done(string text, string detail = "") => new(DoneStatus, text, detail);

    /// <summary>Done, but not all of it.</summary>
    public static Outcome Partly(string text, string detail) => new("warning", text, detail);

    /// <summary>Still going on; replaced by how it ended.</summary>
    public static Outcome Working(string text) => new(WorkingStatus, text);

    /// <summary>Ended before it was done, by the user or because nobody answered.</summary>
    public static Outcome Stopped(string text) => new("cancelled", text);

    public static Outcome Failed(string text) => new(FailedStatus, text);
}
