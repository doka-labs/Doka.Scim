namespace Doka.Scim.Protocol.Async;

/// <summary>The moment a channel received a request, from which an accepted request measures its wait.</summary>
internal sealed record ScimAsyncReception(
    TimeProvider Clock,
    long Timestamp
)
{
    private static readonly TimeSpan s_pollInterval = TimeSpan.FromMilliseconds(50);

    internal TimeSpan Elapsed => Clock.GetElapsedTime(Timestamp);

    /// <summary>Waits until the next look for a result, at most until the wait since the reception ends.</summary>
    internal Task WaitForNextLookAsync(
        TimeSpan wait,
        CancellationToken cancellationToken
    )
    {
        var remaining = wait - Elapsed;
        if (remaining <= TimeSpan.Zero)
        {
            return Task.CompletedTask;
        }

        return Task.Delay(
            remaining < s_pollInterval
                ? remaining
                : s_pollInterval,
            Clock,
            cancellationToken);
    }
}
