namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Retains the identity claim for a scoped SCIM identifier across resource removal.</summary>
[PublicAPI]
public sealed class ScimIdentityReservation
{
    private ScimIdentityReservation(
        string reservationKey
    )
    {
        ReservationKey = reservationKey;
    }

    /// <summary>
    ///     Gets the fixed-length digest of the length-delimited tenant, source and exact resource identifier.
    /// </summary>
    public string ReservationKey { get; }

    internal static void Stage(
        DbContext context,
        string tenantId,
        string sourceId,
        string resourceId
    )
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrEmpty(tenantId);
        ArgumentException.ThrowIfNullOrEmpty(sourceId);
        ArgumentException.ThrowIfNullOrEmpty(resourceId);
        if (!ScimResourceIdAllocator.IsAddressable(resourceId))
        {
            throw new ArgumentException(
                "The resource identifier cannot be reserved for a local SCIM resource.",
                nameof(resourceId));
        }

        var key = KeyFor(tenantId, sourceId, resourceId);
        var session = context.GetService<ScimCreateSession>();
        session.StageReservation(context, new ScimIdentityReservation(key));
    }

    internal static ScimProtocolException Collision() => new(
        ScimHttpStatusCodes.Conflict,
        ScimErrorKeywords.Uniqueness,
        "A generated resource identifier is already reserved.");

    internal static async Task<bool> CommittedCollisionAsync(
        DbContext db,
        HashSet<string> keys,
        CancellationToken cancellationToken
    )
    {
        foreach (var group in keys.Chunk(128))
        {
            if (await db
                .Set<ScimIdentityReservation>()
                .AsNoTracking()
                .AnyAsync(row => group.Contains(row.ReservationKey), cancellationToken)
                .ConfigureAwait(false))
            {
                return true;
            }
        }

        return false;
    }

    internal static string KeyFor(
        string tenantId,
        string sourceId,
        string value
    ) => ScimScopedKey.Compute(tenantId, sourceId, value);
}
