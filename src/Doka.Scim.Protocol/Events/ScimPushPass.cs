namespace Doka.Scim.Protocol.Events;

/// <summary>
///     One push pass over the active feeds, for a host timer to repeat. Keeps the rotating start feed between
///     passes.
/// </summary>
internal sealed partial class ScimPushPass
{
    private readonly IServiceScopeFactory _factory;
    private readonly ILogger _logger;
    private readonly Func<IServiceProvider, ScimPublicationRecoveryFeed, CancellationToken, Task> _send;
    private int _offset;

    /// <summary>Creates the pass of one push worker.</summary>
    /// <param name="factory">Creates the scope of a pass and of each sent SET.</param>
    /// <param name="send">Sends the next pending SET of a feed with the services of its own scope.</param>
    /// <param name="logger">The logger of the worker that repeats the pass.</param>
    internal ScimPushPass(
        IServiceScopeFactory factory,
        Func<IServiceProvider, ScimPublicationRecoveryFeed, CancellationToken, Task> send,
        ILogger logger
    )
    {
        _factory = factory;
        _send = send;
        _logger = logger;
    }

    /// <summary>Sends the next pending SET of every active feed, in parallel lanes within the push policies.</summary>
    internal async Task RunAsync(
        CancellationToken cancellationToken
    )
    {
        await using var di = _factory.CreateAsyncScope();
        var directory = di.ServiceProvider.GetRequiredService<IScimPushFeedDirectory>();
        var feeds = await directory
            .ActiveAsync(cancellationToken)
            .ConfigureAwait(false);

        if (feeds.Count == 0)
        {
            return;
        }

        var first = _offset % feeds.Count;
        _offset = (first + 1) % feeds.Count;
        var service = di.ServiceProvider.GetRequiredService<ScimSetFeedService>();
        var (lanes, parallelism) = await AuthorizeLanesAsync(service, feeds, first, cancellationToken)
            .ConfigureAwait(false);

        if (lanes.Count == 0)
        {
            return;
        }

        await Parallel
            .ForEachAsync(
                RoundRobin(lanes),
                new ParallelOptions
                {
                    CancellationToken = cancellationToken,
                    MaxDegreeOfParallelism = parallelism,
                },
                SendNextAsync)
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Authorizes transmission for every feed, starting at the rotating offset, and returns the lanes each feed
    ///     may use and the parallelism the installation allows.
    /// </summary>
    private async Task<(List<(ScimPublicationRecoveryFeed Feed, int Lanes)> Lanes, int Parallelism)>
        AuthorizeLanesAsync(
            ScimSetFeedService service,
            IReadOnlyList<ScimPublicationRecoveryFeed> feeds,
            int first,
            CancellationToken cancellationToken
        )
    {
        List<(ScimPublicationRecoveryFeed Feed, int Lanes)> lanes = [];
        var parallelism = 1;
        foreach (var feed in feeds
            .Skip(first)
            .Concat(feeds.Take(first)))
        {
            try
            {
                var grant = await service
                    .AuthorizeAsync(feed.Caller, feed.FeedId, ScimSetFeedOperation.Transmit, cancellationToken)
                    .ConfigureAwait(false);

                var receiverLimit = grant.PushPolicy?.ReceiverLimit ?? 4;
                var installationLimit = grant.PushPolicy?.InstallationLimit ?? 32;
                grant.PushPolicy?.Validate();
                parallelism = Math.Max(parallelism, installationLimit);
                lanes.Add((feed, Math.Min(receiverLimit, installationLimit)));
            }
            catch when (!cancellationToken.IsCancellationRequested)
            {
                // WHY: A failed pass must not stop the hosted service; the next pass retries. The exception stays out
                // of the log because host and store exceptions can carry protected request data.
                AttemptFailed(_logger, feed.FeedId);
            }
        }

        return (lanes, parallelism);
    }

    private static IEnumerable<ScimPublicationRecoveryFeed> RoundRobin(
        List<(ScimPublicationRecoveryFeed Feed, int Lanes)> lanes
    )
    {
        for (var i = 0; i < lanes.Max(binding => binding.Lanes); i++)
        {
            // WHY: The indexable collection is walked by index; the body leaves it unchanged.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var feedIndex = 0; feedIndex < lanes.Count; feedIndex++)
            {
                var binding = lanes[feedIndex];
                if (binding.Lanes > i)
                {
                    yield return binding.Feed;
                }
            }
        }
    }

    // WHY: Parallel.ForEachAsync takes this method as its body, and that framework contract returns ValueTask.
    private async ValueTask SendNextAsync(
        ScimPublicationRecoveryFeed feed,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await using var scope = _factory.CreateAsyncScope();
            await _send(scope.ServiceProvider, feed, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ScimSetRejectionException error) when (!cancellationToken.IsCancellationRequested)
        {
            PeerRejected(_logger, feed.FeedId, error.ErrorCode);
        }
        catch when (!cancellationToken.IsCancellationRequested)
        {
            // WHY: A failed pass must not stop the hosted service; the next pass retries. The exception stays out of
            // the log because host and store exceptions can carry protected request data.
            AttemptFailed(_logger, feed.FeedId);
        }
    }

    [LoggerMessage(
        1104,
        LogLevel.Warning,
        "A security event transmission on feed {FeedId} did not complete successfully. Its persisted attempt status "
        + "controls recovery.")]
    private static partial void AttemptFailed(
        ILogger logger,
        string feedId
    );

    [LoggerMessage(
        1106,
        LogLevel.Warning,
        "The SET recipient of feed {FeedId} rejected the delivery with category {ErrorCode}.")]
    private static partial void PeerRejected(
        ILogger logger,
        string feedId,
        string errorCode
    );
}
