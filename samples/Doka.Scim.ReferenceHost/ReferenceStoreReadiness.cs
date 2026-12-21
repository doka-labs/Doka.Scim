using System.Data.Common;

namespace Doka.Scim.ReferenceHost;

internal sealed record ReferenceStoreReadiness(
    bool Reachable,
    string MigrationState,
    int? Missing,
    int? Unexpected
)
{
    internal bool Ready => Reachable && MigrationState == "Current";

    internal static async Task<ReferenceStoreReadiness> InspectAsync(
        IConfiguration configuration,
        CancellationToken cancellationToken
    )
    {
        var options = new DbContextOptionsBuilder<ReferenceContext>();
        ReferenceContext.Configure(options, configuration);
        await using var context = new ReferenceContext(options.Options);
        try
        {
            await context.Database.OpenConnectionAsync(cancellationToken);
        }
        catch (DbException) when (!cancellationToken.IsCancellationRequested)
        {
            return new ReferenceStoreReadiness(false, "Unchecked", null, null);
        }

        var required = context
            .Database
            .GetMigrations()
            .ToHashSet(StringComparer.Ordinal);

        try
        {
            var applied =
                (await context.Database.GetAppliedMigrationsAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);

            var missing = required.Count(id => !applied.Contains(id));
            var unexpected = applied.Count(id => !required.Contains(id));
            var state = (unexpected, missing) switch
            {
                (> 0, _) => "UnrecognizedHistory",
                (_, > 0) => "Pending",
                _ => "Current",
            };

            return new ReferenceStoreReadiness(true, state, missing, unexpected);
        }
        catch (DbException) when (!cancellationToken.IsCancellationRequested)
        {
            return new ReferenceStoreReadiness(true, "UnreadableHistory", null, null);
        }
    }
}
