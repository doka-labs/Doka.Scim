namespace Doka.Scim.Protocol.Events;

/// <summary>One recovery pass over the feeds with approved corrections, for a host timer to repeat.</summary>
internal static class ScimPublicationRecoveryPass
{
    /// <summary>Resumes every active feed in order; the first failure ends the pass.</summary>
    internal static async Task RunAsync(
        IServiceProvider services,
        CancellationToken cancellationToken
    )
    {
        var authority = services.GetRequiredService<IScimPublicationCorrectionAuthority>();
        var recovery = services.GetRequiredService<ScimPublicationRecovery>();
        var active = await authority
            .ActiveAsync(cancellationToken)
            .ConfigureAwait(false);

        // WHY: Index access avoids the enumerator behind the list interface.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var i = 0; i < active.Count; i++)
        {
            var feed = active[i];
            await recovery
                .ResumeAsync(feed.Caller, feed.FeedId, false, cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
