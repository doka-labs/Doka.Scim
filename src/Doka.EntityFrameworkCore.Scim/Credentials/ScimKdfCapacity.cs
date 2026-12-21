namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Shares the host's KDF capacity across SCIM sources, tenants and call sites.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ScimKdfCapacity : IDisposable
{
    private readonly int _queueLimit;
    private readonly SemaphoreSlim _slots;
    private readonly TimeSpan _wait;
    private int _waiting;

    /// <summary>Defaults to one actual derivation and immediate rejection while occupied.</summary>
    public ScimKdfCapacity(
        int active = 1,
        int queueLimit = 0,
        TimeSpan wait = default
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(active);
        ArgumentOutOfRangeException.ThrowIfNegative(queueLimit);
        if (wait < TimeSpan.Zero
            || wait.TotalMilliseconds > int.MaxValue
            || (queueLimit > 0) != (wait > TimeSpan.Zero))
        {
            throw new ArgumentOutOfRangeException(nameof(wait));
        }

        _slots = new SemaphoreSlim(active, active);
        _queueLimit = queueLimit;
        _wait = wait;
    }

    /// <summary>Releases the admission resources after every consumer has stopped.</summary>
    public void Dispose() => _slots.Dispose();

    internal async Task EnterAsync(
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (await _slots
            .WaitAsync(0, cancellationToken)
            .ConfigureAwait(false))
        {
            return;
        }

        if (_queueLimit == 0)
        {
            throw Busy();
        }

        var waiting = Interlocked.Increment(ref _waiting);
        try
        {
            if (waiting > _queueLimit
                || !await _slots
                    .WaitAsync(_wait, cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Busy();
            }
        }
        finally
        {
            Interlocked.Decrement(ref _waiting);
        }
    }

    internal void Exit() => _slots.Release();

    private static ScimProtocolException Busy() => new(
        ScimHttpStatusCodes.ServiceUnavailable,
        null,
        "Credential processing capacity is currently occupied.");
}
