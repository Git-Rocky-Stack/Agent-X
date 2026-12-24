namespace AgentX.Core.Data.VectorDb;

/// <summary>
/// Guards a vector store's database connection. One operation at a time may use it: the indexer
/// inserts while the user searches, and a SQLite connection is not safe to use from two threads.
/// <para>
/// It also lets the store close the connection while the database file is replaced (restore) or
/// re-encrypted, without failing the operations that arrive in the meantime. The first
/// <see cref="SuspendAsync"/> waits its turn, lets the store close its connection and keeps the
/// place; the matching last <see cref="ResumeAsync"/> lets the store reopen and then lets the
/// waiting operations continue. Suspensions nest, so two file operations that overlap cannot
/// reopen the store under each other.
/// </para>
/// <para>
/// A store method enters once per call and never calls another entering method while inside: it
/// would wait for itself forever.
/// </para>
/// </summary>
internal sealed class VectorStoreSuspension
{
    /// <summary>Held by the running operation, or by the suspension for as long as it lasts.</summary>
    private readonly SemaphoreSlim _connection = new(1, 1);

    /// <summary>Serializes suspending, resuming and disposal; guards the two fields below.</summary>
    private readonly SemaphoreSlim _lifecycle = new(1, 1);
    private int _depth;
    private bool _reloadRequested;

    /// <summary>True while at least one suspension is in effect.</summary>
    public bool IsSuspended => Volatile.Read(ref _depth) > 0;

    /// <summary>
    /// Enters an operation, first waiting for the running one or for the end of a suspension.
    /// Dispose the result to leave.
    /// </summary>
    public async ValueTask<IDisposable> EnterAsync(CancellationToken ct)
    {
        await _connection.WaitAsync(ct).ConfigureAwait(false);
        return new Turn(_connection);
    }

    /// <summary>
    /// Starts a suspension. The first one waits for the running operation to leave and then runs
    /// <paramref name="closeConnection"/>; a nested one only counts. When <paramref name="ct"/> is
    /// cancelled while waiting, nothing counts.
    /// </summary>
    public async Task SuspendAsync(Action closeConnection, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(closeConnection);

        await _lifecycle.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_depth == 0)
            {
                await _connection.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    closeConnection();
                }
                catch
                {
                    _connection.Release();
                    throw;
                }
            }

            _depth++;
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <summary>
    /// Ends one suspension. The last one runs <paramref name="reopen"/>, passing whether any of
    /// the suspensions asked for a reload, and then lets the waiting operations in, also when
    /// <paramref name="reopen"/> fails (they then report that the store is not initialized
    /// instead of waiting forever). Does nothing when the store is not suspended.
    /// </summary>
    public async Task ResumeAsync(bool reloadFromDatabase, Func<bool, Task> reopen)
    {
        ArgumentNullException.ThrowIfNull(reopen);

        await _lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_depth == 0)
            {
                return;
            }

            _reloadRequested |= reloadFromDatabase;
            if (_depth > 1)
            {
                _depth--;
                return;
            }

            var reload = _reloadRequested;
            _reloadRequested = false;
            try
            {
                await reopen(reload).ConfigureAwait(false);
            }
            finally
            {
                _depth = 0;
                _connection.Release();
            }
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <summary>
    /// Enters for the disposal of the store: waits for the running operation, and ends a
    /// suspension by taking over its place. Operations still waiting get in once the result is
    /// disposed, and must then report the disposal. Returns null when the running operation has
    /// not left after <paramref name="timeout"/>.
    /// </summary>
    public async Task<IDisposable?> EnterForDisposalAsync(TimeSpan timeout)
    {
        if (!await _lifecycle.WaitAsync(timeout).ConfigureAwait(false))
        {
            return null;
        }

        try
        {
            if (_depth > 0)
            {
                _depth = 0;
                return new Turn(_connection);
            }

            return await _connection.WaitAsync(timeout).ConfigureAwait(false) ? new Turn(_connection) : null;
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    private sealed class Turn(SemaphoreSlim connection) : IDisposable
    {
        private SemaphoreSlim? _connection = connection;

        public void Dispose() => Interlocked.Exchange(ref _connection, null)?.Release();
    }
}
