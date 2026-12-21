namespace Doka.Scim.Protocol.Events;

/// <summary>Approved remote TLS endpoint and request authentication for this feed.</summary>
[PublicAPI]
public sealed record ScimSetPeer(
    Uri Endpoint,
    Func<HttpRequestMessage, CancellationToken, Task> Authenticate
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimSetPeer);
}
