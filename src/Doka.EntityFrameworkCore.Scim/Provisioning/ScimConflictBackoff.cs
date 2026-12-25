namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Waits before a unit that lost a store conflict runs again or looks for the winner's commit.</summary>
internal static class ScimConflictBackoff
{
    private const int LongestSharedRowWindow = 3;
    private static readonly TimeSpan s_initialWindow = TimeSpan.FromMilliseconds(20);

    /// <summary>
    ///     Waits before a lost compare-and-swap on a row that many hosts update runs again. The window stops growing
    ///     at 160 ms.
    /// </summary>
    /// <remarks>
    ///     WHY: A queued caller looks again only after this wait. The bound keeps the wait well below the 500 ms after
    ///     which other hosts take the caller's host for stopped under the default queue wait.
    /// </remarks>
    /// <param name="attempt">The zero-based number of the attempt that just lost.</param>
    /// <param name="cancellationToken">Ends the wait.</param>
    internal static Task DelaySharedRowAsync(
        int attempt,
        CancellationToken cancellationToken
    ) => DelayAsync(Math.Min(attempt, LongestSharedRowWindow), cancellationToken);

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
