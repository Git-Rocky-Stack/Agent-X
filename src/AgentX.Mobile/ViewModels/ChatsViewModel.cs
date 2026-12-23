using AgentX.Mobile.Models;
using AgentX.Mobile.Services;

namespace AgentX.Mobile.ViewModels;

/// <summary>The conversations of the desktop app that are not archived.</summary>
public sealed class ChatsViewModel(AgentXApiClient api) : ListViewModel<ConversationDto>(api)
{
    protected override Task<ApiResult<IReadOnlyList<ConversationDto>>> ReadAsync(CancellationToken ct) => Api.GetConversationsAsync(ct);
}
