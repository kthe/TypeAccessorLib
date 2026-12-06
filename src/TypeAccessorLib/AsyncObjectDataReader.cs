namespace TypeAccessorLib;

/// <summary>A forward-only reader over an asynchronous sequence of reference objects.</summary>
/// <typeparam name="T">The row type.</typeparam>
public sealed class AsyncObjectDataReader<T> : ObjectDataReader<T>
    where T : class
{
    private readonly IAsyncEnumerator<T> _asyncEnumerator;
    private readonly CancellationTokenSource _lifetime;
    private readonly bool _hasRows;
    private T? _first;
    private bool _finished;
    private int _reading;

    /// <summary>Initializes a reader with its prefetched first row.</summary>
    /// <param name="members">The ordered columns.</param>
    /// <param name="enumerator">The owned source enumerator.</param>
    /// <param name="lifetime">The enumeration cancellation source.</param>
    /// <param name="first">The prefetched row, if present.</param>
    private AsyncObjectDataReader(
        MemberAccessor<T>[] members,
        IAsyncEnumerator<T> enumerator,
        CancellationTokenSource lifetime,
        T? first)
        : base(Array.Empty<T>(), members)
    {
        _asyncEnumerator = enumerator;
        _lifetime = lifetime;
        _first = first;
        _hasRows = first is not null;
        _finished = first is null;
    }

    /// <summary>Starts enumeration and captures the first row for <see cref="HasRows"/>.</summary>
    /// <param name="source">The asynchronous source.</param>
    /// <param name="members">The validated columns.</param>
    /// <param name="cancellationToken">The lifetime cancellation token.</param>
    /// <returns>The initialized reader.</returns>
    internal static async ValueTask<AsyncObjectDataReader<T>> CreateAsync(
        IAsyncEnumerable<T> source,
        MemberAccessor<T>[] members,
        CancellationToken cancellationToken)
    {
        var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        IAsyncEnumerator<T>? enumerator = null;
        try
        {
            enumerator = source.GetAsyncEnumerator(lifetime.Token);
            bool moved = await enumerator.MoveNextAsync().ConfigureAwait(false);
            lifetime.Token.ThrowIfCancellationRequested();
            T? first = moved ? enumerator.Current : null;

            // Null objects cannot satisfy the advertised row schema.
            if (moved && first is null)
            {
                throw new InvalidOperationException("The source yielded a null row.");
            }

            var reader = new AsyncObjectDataReader<T>(members, enumerator, lifetime, first);
            return reader;
        }
        catch
        {
            // The caller cannot dispose a reader that was never returned.
            try
            {
                if (enumerator is not null)
                {
                    await enumerator.DisposeAsync().ConfigureAwait(false);
                }
            }
            finally
            {
                lifetime.Dispose();
            }

            throw;
        }
    }

    /// <inheritdoc />
    public override bool HasRows
    {
        get
        {
            // HasRows is known from the factory's asynchronous prefetch.
            if (IsClosed)
            {
                throw new InvalidOperationException("The reader is closed.");
            }

            return _hasRows;
        }
    }

    /// <summary>Rejects synchronous iteration of an asynchronous source.</summary>
    /// <returns>This method never returns.</returns>
    /// <exception cref="NotSupportedException">Use <see cref="ReadAsync(CancellationToken)"/> instead.</exception>
    public override bool Read()
    {
        throw new NotSupportedException("Use ReadAsync to enumerate an asynchronous source.");
    }

    /// <inheritdoc />
    public override async Task<bool> ReadAsync(CancellationToken cancellationToken)
    {
        // Do not allow overlapping MoveNextAsync operations on a single enumerator.
        if (Interlocked.Exchange(ref _reading, 1) != 0)
        {
            throw new InvalidOperationException("A read operation is already in progress.");
        }

        try
        {
            if (IsClosed)
            {
                throw new InvalidOperationException("The reader is closed.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            _lifetime.Token.ThrowIfCancellationRequested();

            // The first row was already obtained to make HasRows meaningful.
            if (_first is not null)
            {
                SetCurrentRow(_first);
                _first = null;
                return true;
            }

            SetCurrentRow(null);
            if (_finished)
            {
                return false;
            }

            using CancellationTokenRegistration registration = cancellationToken.Register(
                static state => ((CancellationTokenSource)state!).Cancel(),
                _lifetime);
            bool moved = await _asyncEnumerator.MoveNextAsync().ConfigureAwait(false);
            _lifetime.Token.ThrowIfCancellationRequested();

            // Reject null rows rather than returning an invalid data record.
            if (moved)
            {
                T row = _asyncEnumerator.Current ?? throw new InvalidOperationException("The source yielded a null row.");
                SetCurrentRow(row);
            }
            else
            {
                _finished = true;
            }

            return moved;
        }
        finally
        {
            Volatile.Write(ref _reading, 0);
        }
    }

    /// <summary>Synchronously closes the reader and waits for asynchronous disposal.</summary>
    public override void Close()
    {
        // Run disposal outside the caller's synchronization context to avoid context deadlocks.
        Task.Run(async () => await DisposeAsync().ConfigureAwait(false)).GetAwaiter().GetResult();
    }

    /// <inheritdoc />
    public override Task CloseAsync()
    {
        Task task = DisposeAsync().AsTask();
        return task;
    }

    /// <inheritdoc />
    public override async ValueTask DisposeAsync()
    {
        // Disposal is idempotent and marks the reader closed even if the enumerator fails.
        if (IsClosed)
        {
            return;
        }

        base.Close();
        try
        {
            await _asyncEnumerator.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            _lifetime.Dispose();
        }
    }
}
