namespace Doka.Scim.Protocol.Async;

/// <summary>Selects the pending operations a worker may attempt now.</summary>
/// <param name="DueBy">Excludes operations whose next attempt lies after this instant.</param>
/// <param name="OrderedAfter">
///     Excludes a part of a Bulk request accepted after this instant while an earlier part in execution order is
///     pending. A part accepted at or before it is past its retry lifetime and no longer has to wait.
/// </param>
/// <param name="OnlyWaiting">
///     Selects nothing but parts of a Bulk request with such an earlier part. A worker looks for them apart from the
///     operations whose turn it is, so that neither of the two uses up the attempts of the other.
/// </param>
[PublicAPI]
public sealed record ScimAsyncDueFilter(
    DateTimeOffset DueBy,
    DateTimeOffset OrderedAfter,
    bool OnlyWaiting = false
);
