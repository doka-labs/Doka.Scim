namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     Operation identity and opaque reason code. Targets and their revisions are immutable for this operation
///     identity.
/// </summary>
[PublicAPI]
public sealed record ScimResumeIntent(
    Guid OperationId,
    string ReasonCode,
    IReadOnlyList<ScimResumeTarget> Targets
);
