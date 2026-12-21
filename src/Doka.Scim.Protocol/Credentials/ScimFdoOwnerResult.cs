namespace Doka.Scim.Protocol.Credentials;

/// <summary>
///     Classified owner result. An accepted import carries exact, independently verifiable target-side effect
///     evidence.
/// </summary>
[PublicAPI]
public sealed record ScimFdoOwnerResult(
    ScimTargetOutcome Outcome,
    ScimVerifiedTargetEffect? Receipt = null,
    TimeSpan? RetryAfter = null
);
