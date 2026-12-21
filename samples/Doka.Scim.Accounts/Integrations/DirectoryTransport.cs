namespace Doka.Scim.Accounts.Integrations;

// WHY: The service container creates the transport.
[UsedImplicitly]
internal sealed class DirectoryTransport : IScimTargetReceiver
{
    private readonly EfScimFencedTarget<ApplicationDirectory> _recipient;
    private readonly DemoTransportState _transport;

    public DirectoryTransport(
        EfScimFencedTarget<ApplicationDirectory> recipient,
        DemoTransportState transport
    )
    {
        _recipient = recipient;
        _transport = transport;
    }

    public bool CanRepeatUnknown => _recipient.CanRepeatUnknown;

    public Task<bool> IsAuthorizedAsync(
        ScimTargetOperation operation,
        IReadOnlyList<string> fields,
        CancellationToken cancellationToken
    ) => _recipient.IsAuthorizedAsync(operation, fields, cancellationToken);

    public async Task<ScimTargetResult> DeliverAsync(
        ScimTargetOperation operation,
        JsonElement values,
        CancellationToken cancellationToken
    )
    {
        var result = await _recipient
            .DeliverAsync(operation, values, cancellationToken)
            .ConfigureAwait(false);

        return result.Outcome == ScimTargetOutcome.Confirmed && _transport.LoseAcknowledgement()
            ? new ScimTargetResult(ScimTargetOutcome.Unknown)
            : result;
    }
}
