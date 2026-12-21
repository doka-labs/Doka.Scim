namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Waits before a unit that lost a store conflict runs again or looks for the winner's commit.</summary>
internal static class ScimConflictBackoff
{
    private static readonly TimeSpan s_initialWindow = TimeSpan.FromMilliseconds(20);

    /// <summary>
    ///     Waits between half and all of a window that starts at 20 ms and doubles with each attempt.
    /// </summary>
    /// <remarks>
    ///     The random share spreads concurrent losers so they do not collide again at the same moment, and the lower
    ///     half keeps every repetition from starting immediately.
    /// </remarks>
    /// <param name="attempt">The zero-based number of the attempt that just failed; at most 16.</param>
    /// <param name="cancellationToken">Ends the wait.</param>
    internal static Task DelayAsync(
        int attempt,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(attempt);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(attempt, 16);
        var window = s_initialWindow * (1 << attempt);
        var delay = window * (0.5 + 0.5 * Random.Shared.NextDouble());

        return Task.Delay(delay, cancellationToken);
    }
}
