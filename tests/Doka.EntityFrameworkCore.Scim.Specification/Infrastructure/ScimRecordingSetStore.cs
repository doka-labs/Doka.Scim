using Doka.Scim.Protocol.Events;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     Forwards every call to the store, records the requests of its polls and, once the first poll is answered,
///     runs the optional step that changes the feed between two rounds.
/// </summary>
internal sealed class ScimRecordingSetStore : IScimSetStore
{
    private readonly Func<Task>? _afterFirstPoll;
    private readonly IScimSetStore _inner;
    private readonly List<ScimSetPoll> _recorded;

    internal ScimRecordingSetStore(
        IScimSetStore inner,
        List<ScimSetPoll> recorded,
        Func<Task>? afterFirstPoll = null
    )
    {
        _inner = inner;
        _recorded = recorded;
        _afterFirstPoll = afterFirstPoll;
    }

    public Task StageAsync(
        ScimSetFeed feed,
        bool incoming,
        ScimSetItem item,
        string contentDigest,
        CancellationToken cancellationToken
    ) => _inner.StageAsync(feed, incoming, item, contentDigest, cancellationToken);

    public Task<ScimSetPage> DeliverAsync(
        ScimSetFeed feed,
        int maximum,
        int maximumBytes,
        CancellationToken cancellationToken
    ) => _inner.DeliverAsync(feed, maximum, maximumBytes, cancellationToken);

    public async Task<ScimSetPollPage> PollAsync(
        ScimSetFeed feed,
        ScimSetPoll request,
        int maximum,
        int maximumBytes,
        Func<ScimSetItem, string?> open,
        CancellationToken cancellationToken
    )
    {
        _recorded.Add(request);
        var page = await _inner
            .PollAsync(feed, request, maximum, maximumBytes, open, cancellationToken)
            .ConfigureAwait(false);

        if (_recorded.Count == 1
            && _afterFirstPoll is not null)
        {
            await _afterFirstPoll()
                .ConfigureAwait(false);
        }

        return page;
    }

    public Task ConfirmAsync(
        ScimSetFeed feed,
        ScimSetPoll poll,
        CancellationToken cancellationToken
    ) => _inner.ConfirmAsync(feed, poll, cancellationToken);

    public Task<bool> ResumeAsync(
        ScimSetFeed feed,
        string eventId,
        Func<ScimSetFeed, string, CancellationToken, Task<Guid?>> verify,
        CancellationToken cancellationToken
    ) => _inner.ResumeAsync(feed, eventId, verify, cancellationToken);

    public Task<ScimSetItem?> RecoverAsync(
        ScimSetFeed feed,
        bool incoming,
        string id,
        TimeSpan recoveryWindow,
        CancellationToken cancellationToken
    ) => _inner.RecoverAsync(feed, incoming, id, recoveryWindow, cancellationToken);

    public Task<IReadOnlyList<ScimPublicationBlock>> BlocksAsync(
        ScimSetFeed feed,
        int maximum,
        ScimPublicationBlock? after,
        CancellationToken cancellationToken
    ) => _inner.BlocksAsync(feed, maximum, after, cancellationToken);

    public Task<bool> ReleaseBlockAsync(
        ScimSetFeed feed,
        ScimPublicationBlock block,
        ScimPreparedPublication replacement,
        CancellationToken cancellationToken
    ) => _inner.ReleaseBlockAsync(feed, block, replacement, cancellationToken);

    public Task<int> PurgeAsync(
        TimeSpan recoveryWindow,
        int maximum,
        CancellationToken cancellationToken
    ) => _inner.PurgeAsync(recoveryWindow, maximum, cancellationToken);
}
