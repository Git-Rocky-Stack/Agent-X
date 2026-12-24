using AgentX.Mobile.Models;
using AgentX.Mobile.Services;

namespace AgentX.Mobile.ViewModels;

/// <summary>The documents of the knowledge vault.</summary>
public sealed class DocumentsViewModel(AgentXApiClient api) : ListViewModel<DocumentDto>(api)
{
    protected override Task<ApiResult<IReadOnlyList<DocumentDto>>> ReadAsync(CancellationToken ct) => Api.GetDocumentsAsync(ct);
}
