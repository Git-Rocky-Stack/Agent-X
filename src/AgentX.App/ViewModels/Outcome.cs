namespace AgentX.App.ViewModels;

/// <summary>How an action ended, in the user's language. Shown by Controls/OutcomeNote beside the key that started it.</summary>
/// <param name="Status">A state token such as "completed" (see StatusToneResolver).</param>
/// <param name="Text">What happened, in a few words; for a failure also what to do.</param>
/// <param name="Detail">What else is worth knowing, in a sentence, or empty.</param>
public sealed record Outcome(string Status, string Text, string Detail = "")
{
    private const string FailedStatus = "failed";

    public bool IsFailure => Status == FailedStatus;

    public static Outcome Done(string text, string detail = "") => new("completed", text, detail);

    /// <summary>Done, but not all of it.</summary>
    public static Outcome Partly(string text, string detail) => new("warning", text, detail);

    public static Outcome Failed(string text) => new(FailedStatus, text);
}
