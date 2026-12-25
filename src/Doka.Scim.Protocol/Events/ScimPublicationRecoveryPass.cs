namespace Doka.Scim.Protocol.Events;

/// <summary>One recovery pass over the feeds with approved corrections, for a host timer to repeat.</summary>
internal static partial class ScimPublicationRecoveryPass
{
    /// <summary>
    ///     Resumes every active feed in order. A feed that fails is logged and left for the next pass; the other
    ///     feeds are resumed.
    /// </summary>
    internal static async Task RunAsync(
        IServiceScopeFactory factory,
        ILogger logger,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<ScimPublicationRecoveryFeed> active;
        await using (var directory = factory.CreateAsyncScope())
        {
            active = await directory
                .ServiceProvider
                .GetRequiredService<IScimPublicationCorrectionAuthority>()
                .ActiveAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        // WHY: Index access avoids the enumerator behind the list interface.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var i = 0; i < active.Count; i++)
        {
            var feed = active[i];
            try
            {
                // WHY: Each feed has a scope of its own, because a failed feed can leave tracked changes in the
                // database context of its scope, which the next feed would save.
                await using var scope = factory.CreateAsyncScope();
                await scope
                    .ServiceProvider
                    .GetRequiredService<ScimPublicationRecovery>()
                    .ResumeAsync(feed.Caller, feed.FeedId, false, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch when (!cancellationToken.IsCancellationRequested)
            {
                // WHY: One feed must not hold the obligations of the others back. The exception stays out of the log
                // because host and store exceptions can carry protected request data.
                FeedFailed(logger, feed.FeedId);
            }
        }
    }

    [LoggerMessage(
        1108,
        LogLevel.Error,
        "Recovery of the blocked publications of feed {FeedId} failed. They stay blocked until a later pass succeeds.")]
    private static partial void FeedFailed(
        ILogger logger,
        string feedId
    );
}
