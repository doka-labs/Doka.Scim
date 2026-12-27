namespace Doka.EntityFrameworkCore.Scim;

/// <summary>The cleanup of the records that a receiver keeps next to the delivery messages.</summary>
/// <param name="Due">Returns records that are due at a time; an empty result spares the pass its unit.</param>
/// <param name="CleanAsync">Cleans one batch inside the unit of the dispatcher.</param>
internal sealed record ScimReceiverCleanup(
    Func<long, IQueryable<string>> Due,
    Func<ScimCreateSession, long, CancellationToken, Task> CleanAsync
);
