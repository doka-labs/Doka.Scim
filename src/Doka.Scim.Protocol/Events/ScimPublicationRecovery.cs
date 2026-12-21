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

    /// <summary>Automatic and manual first issuance of individually authorized historical obligations.</summary>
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

                var outcome = await ScimPublicationSeal
                    .SealAsync(
                        feed,
                        rule.NewAgreement,
                        paths,
                        block.Transaction,
                        block.Occurred,
                        block.SubjectUri,
                        events,
                        _protection,
                        _clock)
                    .ConfigureAwait(false);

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
