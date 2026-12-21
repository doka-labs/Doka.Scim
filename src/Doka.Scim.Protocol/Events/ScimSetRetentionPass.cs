namespace Doka.Scim.Protocol.Events;

/// <summary>One retention pass over the stored security events, for a host timer to repeat.</summary>
internal static class ScimSetRetentionPass
{
    /// <summary>Removes expired processing history and receiver holds, then expired originals.</summary>
    internal static async Task RunAsync(
        IServiceProvider services,
        ScimSetTransportOptions options,
        CancellationToken cancellationToken
    )
    {
        await services
            .GetRequiredService<IScimSetProcessingStore>()
            .CleanAsync(options.ReceiverHold, options.HistoryLifetime, 100, cancellationToken)
            .ConfigureAwait(false);

        await services
            .GetRequiredService<IScimSetStore>()
            .PurgeAsync(options.RecoveryWindow, 100, cancellationToken)
            .ConfigureAwait(false);
    }
}
