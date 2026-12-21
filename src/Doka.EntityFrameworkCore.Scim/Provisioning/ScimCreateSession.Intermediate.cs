namespace Doka.EntityFrameworkCore.Scim;

internal sealed partial class ScimCreateSession
{
    /// <summary>
    ///     Saves the staged changes inside the active unit, under the same authorization as the commit save, so a later
    ///     step can read their effects; the claims stay for the failure diagnosis of the unit.
    /// </summary>
    /// <remarks>
    ///     A unit starts without SCIM entries in the host context, and its rollback detaches every entry the unit
    ///     tracked, so the accepted changes do not outlive a failed unit.
    /// </remarks>
    internal async Task<int> SaveWithinUnitAsync(
        DbContext db,
        CancellationToken cancellationToken
    )
    {
        RequireStagingTransaction(db);
        AllowSave();
        try
        {
            var saved = await db
                .SaveChangesAsync(cancellationToken)
                .ConfigureAwait(false);

            _approved.Clear();

            return saved;
        }
        finally
        {
            _canSave = false;
        }
    }
}
