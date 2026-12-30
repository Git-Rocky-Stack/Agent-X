using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Sync;
using Serilog;

namespace AgentX.App.ViewModels;

/// <summary>
/// The sentence a delete question adds when Collaborative Sync carries the deletion to the other
/// computers.
/// </summary>
public static class SyncDeletionNote
{
    /// <summary>
    /// The sentence, or null when only this computer is affected. The question is asked without it
    /// when that cannot be found out.
    /// </summary>
    public static async Task<string?> ForAsync(
        ISyncService sync, ILocalizationService localization, string kind, params IReadOnlyCollection<long> ids)
    {
        try
        {
            if (!await sync.DeletionReachesOthersAsync(kind, ids))
            {
                return null;
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not find out whether sync carries this deletion to other computers");
            return null;
        }

        return kind == DeletedKinds.Conversation
            ? localization.GetString("Sync_ConversationDeletionNote")
            : localization.GetString("Sync_DeletionNote");
    }
}
