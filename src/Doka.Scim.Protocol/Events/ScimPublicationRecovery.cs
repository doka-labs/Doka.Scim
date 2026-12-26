namespace Doka.Scim.Protocol.Events;

/// <summary>Automatic and manual first issuance of individually authorized historical obligations.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ScimPublicationRecovery
{
    private readonly IScimPublicationCorrectionAuthority _authority;
    private readonly TimeProvider _clock;
    private readonly IDataProtectionProvider _protection;
    private readonly ScimSetFeedService _service;
    private readonly IScimSetStore _store;

    /// <summary>Creates the recovery on the event store of the host.</summary>
    /// <param name="service">Authorizes the feed and issues the tokens.</param>
    /// <param name="store">Holds the blocked originals.</param>
    /// <param name="authority">Authorizes each historical change for its recipient.</param>
    /// <param name="protection">Opens and seals the stored originals.</param>
    /// <param name="clock">Dates the issued tokens.</param>
    public ScimPublicationRecovery(
        ScimSetFeedService service,
        IScimSetStore store,
        IScimPublicationCorrectionAuthority authority,
        IDataProtectionProvider protection,
        TimeProvider clock
    )
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(authority);
        ArgumentNullException.ThrowIfNull(protection);
        ArgumentNullException.ThrowIfNull(clock);

        _service = service;
        _store = store;
        _authority = authority;
        _protection = protection;
        _clock = clock;
    }

    /// <summary>
    ///     Rechecks a feed's blocked originals and materializes each authorized historical change at most once.
    /// </summary>
    public async Task<int> ResumeAsync(
        ClaimsPrincipal caller,
        string feedId,
        bool manual,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(feedId);

        var feed = await _service
            .AuthorizeAsync(caller, feedId, ScimSetFeedOperation.Recover, cancellationToken)
            .ConfigureAwait(false);

        var released = 0;
        ScimPublicationBlock? after = null;
        while (true)
        {
            var blocks = await _store
                .BlocksAsync(feed.Feed, 128, after, cancellationToken)
                .ConfigureAwait(false);

            // WHY: Index access avoids the enumerator behind the list interface.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var i = 0; i < blocks.Count; i++)
            {
                var block = blocks[i];
                var rule = await _authority
                    .AuthorizeAsync(feed, block, caller, manual, cancellationToken)
                    .ConfigureAwait(false);

                if (rule is null
                    || rule.OriginalAgreement != block.Agreement
                    || rule.OriginalTransaction != block.Transaction
                    || string.IsNullOrEmpty(rule.NewAgreement)
                    || rule.NewAgreement == rule.OriginalAgreement
                    || (rule.RequiresManualRelease && !manual))
                {
                    continue;
                }

                var paths = block
                    .NoticePaths
                    .Where(rule.AllowsNoticePath)
                    .ToArray();

                if (paths.Length == 0)
                {
                    continue;
                }

                var events = ScimSecurityEvents.TryProvisioning(block.Method, paths, null, null, feed.EventPolicy);
                if (events is null)
                {
                    continue;
                }

                // WHY: The host decided on this correction after the pass was authorized. A grant or disclosure that
                // changed in between must stop the release, because an issued event cannot be taken back.
                var current = await _service
                    .AuthorizeAsync(caller, feedId, ScimSetFeedOperation.Recover, cancellationToken)
                    .ConfigureAwait(false);

                if (!current.HasSameDisclosure(feed))
                {
                    throw new ScimProtocolException(
                        ScimHttpStatusCodes.Conflict,
                        null,
                        "The feed changed during the recovery.");
                }

                var outcome = ScimPublicationSeal.Seal(
                    feed,
                    rule.NewAgreement,
                    paths,
                    block.Transaction,
                    block.Occurred,
                    block.SubjectUri,
                    events,
                    _protection,
                    _clock,
                    null,
                    cancellationToken);

                if (await _store
                    .ReleaseBlockAsync(feed.Feed, block, outcome, cancellationToken)
                    .ConfigureAwait(false))
                {
                    released++;
                }
            }

            if (blocks.Count < 128)
            {
                return released;
            }

            after = blocks[^1];
        }
    }
}
