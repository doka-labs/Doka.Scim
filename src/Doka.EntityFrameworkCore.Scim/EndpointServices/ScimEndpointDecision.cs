namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     Data-minimal service-side authorization result bound to the peer and the selected current credential
///     revisions.
/// </summary>
[PublicAPI]
public sealed class ScimEndpointDecision
{
    private ScimEndpointPeer? _peer;

    internal ScimEndpointDecision(
        string policyRevision,
        ScimEndpointPeer peer,
        IReadOnlyList<ScimEndpointBindingId> members,
        IReadOnlyList<string> permissions,
        DateTimeOffset validUntil
    )
    {
        (PolicyRevision, Connection, Members, Permissions, ValidUntil) =
            (policyRevision, peer.Connection, members, permissions, validUntil);

        _peer = peer;
    }

    /// <summary>Installed policy revision verified for this access.</summary>
    public string PolicyRevision { get; }

    /// <summary>Originating service connection.</summary>
    public Guid Connection { get; }

    /// <summary>Every independently authenticated endpoint binding.</summary>
    public IReadOnlyList<ScimEndpointBindingId> Members { get; }

    /// <summary>Authorized permission contributions of these bindings for this device and service.</summary>
    public IReadOnlyList<string> Permissions { get; }

    /// <summary>Exclusive end of evidence validity.</summary>
    public DateTimeOffset ValidUntil { get; }

    internal bool TryConsume() => Interlocked.Exchange(ref _peer, null)
            ?.IsActive
        == true;

    internal void EndAdmission() => Interlocked.Exchange(ref _peer, null);
}
