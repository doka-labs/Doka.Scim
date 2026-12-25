namespace Doka.AspNetCore.Scim.Events;

/// <summary>Connected RFC 8935 push sender and RFC 8936 polling receiver for previously authorized TLS peers.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ScimSetTransport
{
    // WHY: The wrappers stay asynchronous so that a missing argument still faults the returned task instead of
    // throwing at the call, as before the rules moved into the protocol package.
    internal const string Client = "Doka.Scim.SET";
    private readonly ScimSetTransmission _transmission;

    /// <summary>Creates the transport for the feeds of one event service.</summary>
    /// <param name="clients">Creates the HTTP client that push and poll requests use.</param>
    /// <param name="service">Authorizes each feed and stores accepted tokens.</param>
    /// <param name="pushes">Holds the outstanding push deliveries and their outcomes.</param>
    /// <param name="options">The peers and limits of the transport.</param>
    /// <param name="clock">Measures attempt timeouts and deadlines.</param>
    /// <param name="audit">Records access to the event endpoints; null records nothing.</param>
    /// <param name="loggers">Creates the logger of the transport; null logs nothing.</param>
    public ScimSetTransport(
        IHttpClientFactory clients,
        ScimSetFeedService service,
        IScimPushStore pushes,
        ScimSetTransportOptions options,
        TimeProvider clock,
        IScimAccessAudit? audit = null,
        ILoggerFactory? loggers = null
    )
    {
        ArgumentNullException.ThrowIfNull(clients);
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(pushes);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(clock);

        _transmission = new ScimSetTransmission(
            service,
            pushes,
            options,
            clock,
            () => clients.CreateClient(Client),
            traceParent => ScimHostTelemetry.StartContinuation("scim.set.push", traceParent),
            new ScimAccessTrail(() => audit, () => loggers, clock));
    }

    /// <summary>Sends one outstanding original. Only an empty HTTP 202 can confirm the delivery.</summary>
    /// <exception cref="TimeoutException">
    /// The attempt exceeded the push policy's attempt timeout or its deadline. Its outcome is recorded like any other
    /// failed attempt; cancellation through <paramref name="cancellationToken" /> still ends with
    /// <see cref="OperationCanceledException" />.
    /// </exception>
    public async Task<bool> SendNextAsync(
        ClaimsPrincipal caller,
        string feedId,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(feedId);

        return await _transmission
            .SendNextAsync(caller, feedId, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Polls a remote source, verifies each token, durably records accepted events, and acknowledges the exact
    ///     outcomes.
    /// </summary>
    public async Task<int> CollectAsync(
        ClaimsPrincipal caller,
        string feedId,
        bool returnImmediately,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(feedId);

        return await _transmission
            .CollectAsync(caller, feedId, returnImmediately, cancellationToken)
            .ConfigureAwait(false);
    }
}
