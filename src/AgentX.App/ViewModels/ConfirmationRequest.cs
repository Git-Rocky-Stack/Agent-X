using Serilog;

namespace AgentX.App.ViewModels;

/// <summary>
/// A question a view model asks before a destructive action: the dialog title, the message,
/// and the texts of the confirm and cancel buttons. The page shows it (a ContentDialog whose
/// default button is Cancel) and answers true only when the user confirms.
/// </summary>
public sealed record ConfirmationRequest(string Title, string Message, string ConfirmText, string CancelText)
{
    /// <summary>The same question with <paramref name="note"/> as a paragraph of its own, if there is one.</summary>
    public ConfirmationRequest WithNote(string? note) =>
        note is null ? this : this with { Message = $"{Message}\n\n{note}" };

    /// <summary>
    /// Asks <paramref name="confirm"/>. No handler, or a dialog that fails to open, counts as
    /// "not confirmed": nothing is deleted without an answer.
    /// </summary>
    public async Task<bool> IsConfirmedByAsync(Func<ConfirmationRequest, Task<bool>>? confirm)
    {
        if (confirm is null)
        {
            Log.Warning("No confirmation handler is attached; '{Title}' was not carried out", Title);
            return false;
        }

        try
        {
            return await confirm(this);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "The confirmation '{Title}' could not be shown", Title);
            return false;
        }
    }
}
