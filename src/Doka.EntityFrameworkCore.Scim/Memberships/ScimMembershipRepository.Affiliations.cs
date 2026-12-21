namespace Doka.EntityFrameworkCore.Scim;

internal static partial class ScimMembershipRepository
{
    private static async Task AdvanceGenerationAsync(
        DbContext db,
        string inventory,
        ScimCreateSession session,
        CancellationToken cancellationToken
    )
    {
        var row = await db
            .Set<ScimMembershipGeneration>()
            .AsTracking()
            .SingleOrDefaultAsync(r => r.InventoryDigest == inventory, cancellationToken)
            .ConfigureAwait(false);

        if (row is null)
        {
            session.Approve(
                db.Add(
                    new ScimMembershipGeneration(inventoryDigest: inventory)
                    {
                        Revision = 1,
                    }));
        }
        else
        {
            var entry = db.Entry(row);
            entry.Property(r => r.Revision)
                .CurrentValue = checked(row.Revision + 1);

            session.Approve(entry);
        }
    }
}
