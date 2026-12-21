namespace Doka.EntityFrameworkCore.Scim.MySql.Tests.Queries;

/// <summary>
/// The search cases on a session that sorts only the first 64 bytes, so keys that share a longer prefix must still
/// be compared in full.
/// </summary>
public sealed class MySqlShortSortSearchCaseTests : ScimSearchCaseSpecification<MySqlServer>
{
    public MySqlShortSortSearchCaseTests(
        MySqlServer server
    ) : base(server) { }

    protected override Task PrepareSessionAsync(
        DbContext db,
        CancellationToken cancellationToken
    ) => db.Database.ExecuteSqlRawAsync("SET SESSION max_sort_length = 64", cancellationToken);
}
