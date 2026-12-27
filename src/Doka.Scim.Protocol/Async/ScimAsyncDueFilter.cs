namespace Doka.Scim.Protocol.Async;

/// <summary>Selects the pending operations a worker may attempt now.</summary>
/// <param name="DueBy">Excludes operations whose next attempt lies after this instant.</param>
/// <param name="OrderedAfter">
///     Excludes a part of a Bulk request accepted after this instant while an earlier part in execution order is
///     pending. A part accepted at or before it is past its retry lifetime and no longer has to wait.
/// </param>
[PublicAPI]
public sealed record ScimAsyncDueFilter(
    DateTimeOffset DueBy,
    DateTimeOffset OrderedAfter
);
