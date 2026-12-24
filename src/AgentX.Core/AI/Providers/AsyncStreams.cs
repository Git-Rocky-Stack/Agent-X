using System.Runtime.CompilerServices;

namespace AgentX.Core.AI.Providers;

/// <summary>Helpers for streams that come from a library.</summary>
internal static class AsyncStreams
{
    /// <summary>
    /// Takes every step of <paramref name="source"/> on the thread pool. A stream that calls itself
    /// asynchronous can still block the thread that asks for the next item: OllamaSharp waits
    /// synchronously for the next line, and LLamaSharp builds its context before the first token.
    /// A view model asks from the interface thread, where such a wait freezes the window and
    /// nobody can press Stop.
    /// </summary>
    public static async IAsyncEnumerable<T> OnThreadPoolAsync<T>(
        this IAsyncEnumerable<T> source,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var items = source.GetAsyncEnumerator(ct);
        try
        {
            while (await Task.Run(() => items.MoveNextAsync().AsTask(), CancellationToken.None).ConfigureAwait(false))
            {
                yield return items.Current;
            }
        }
        finally
        {
            await items.DisposeAsync().ConfigureAwait(false);
        }
    }
}
