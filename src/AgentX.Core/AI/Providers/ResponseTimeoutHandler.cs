using AgentX.Core.Constants;

namespace AgentX.Core.AI.Providers;

/// <summary>
/// Limits how long an AI server may take until its answer begins: the time to load the model and
/// read the prompt. The answer itself may take as long as it needs. A server that exceeds the
/// limit fails the request with an <see cref="HttpRequestException"/>. The timeout of
/// <see cref="HttpClient"/> would surface as a cancellation instead, and look as if the user had
/// stopped the answer.
/// </summary>
internal sealed class ResponseTimeoutHandler : DelegatingHandler
{
    private readonly TimeSpan _limit;

    private ResponseTimeoutHandler(HttpMessageHandler innerHandler, TimeSpan limit)
        : base(innerHandler) => _limit = limit;

    /// <summary>A client over <paramref name="innerHandler"/> with this limit.</summary>
    public static HttpClient CreateClient(HttpMessageHandler innerHandler, TimeSpan limit) =>
        new(new ResponseTimeoutHandler(innerHandler, limit))
        {
            // Comes after the limit, for an answer that is read as a whole and stops halfway.
            Timeout = limit + TimeSpan.FromMinutes(1)
        };

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        // Only a POST asks a model to work; a list of models is ready at once.
        var limit = request.Method == HttpMethod.Post ? _limit : AppConstants.DefaultHttpTimeout;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(limit);

        try
        {
            return await base.SendAsync(request, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new HttpRequestException(
                $"The AI server did not begin to answer within {limit.TotalSeconds:0} seconds.", ex);
        }
    }
}
