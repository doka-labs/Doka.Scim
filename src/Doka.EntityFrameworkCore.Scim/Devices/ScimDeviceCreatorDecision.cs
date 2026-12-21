namespace Doka.EntityFrameworkCore.Scim;

/// <summary>A host-confirmed lifecycle transition. A cleared retirement requires an authorized correction of a specific
/// prior revision.</summary>
/// <param name="Creator">Stable SCIM client identifier in the scoped inventory.</param>
/// <param name="Incarnation">Immutable host identity incarnation.</param>
/// <param name="ExpectedRevision">Previously recorded host decision revision, or zero for an initial decision.</param>
/// <param name="Revision">New authoritative, monotonically increasing revision.</param>
/// <param name="PermanentlyRetired">True for confirmed permanent retirement. False corrects the named prior
/// retirement.</param>
/// <param name="Evidence">Opaque, nonsecret identifier for the host's decision evidence.</param>
/// <param name="PolicyGeneration">Authoritative policy version for this transition.</param>
[PublicAPI]
public sealed record ScimDeviceCreatorDecision(
    string Creator,
    string Incarnation,
    long ExpectedRevision,
    long Revision,
    bool PermanentlyRetired,
    string Evidence,
    string PolicyGeneration
);
