namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimStoreIntegrationSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task SaveCursorAsync_ManyExpiredCursors_RemovesABoundedNumberAndKeepsLiveOnes(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var services = host.CreateScope();
        var context = services.ServiceProvider.GetRequiredService<ScimAdapterContext>();
        var now = DateTimeOffset.UtcNow;
        for (var index = 0; index < ScimIndependentCommit.ExpiredRowsPerWrite + 5; index++)
        {
            await InsertCursorAsync(context, index, now.AddHours(-1), cancellationToken);
        }

        await InsertCursorAsync(context, 9999, now.AddHours(1), cancellationToken);
        var store = services.ServiceProvider.GetRequiredService<IScimCursorStateStore>();

        // Act
        await store.SaveAsync(
            new ScimProvisioningScope("tenant", "source", "actor"),
            "new-cursor",
            [1],
            now.AddHours(1),
            cancellationToken);

        // Assert
        var live = now.UtcTicks;
        var rows = await context
            .Set<ScimCursorReference>()
            .AsNoTracking()
            .Select(row => row.ExpiresUtcTicks > live)
            .ToListAsync(cancellationToken);

        Assert.Equal((5, 2), (rows.Count(isLive => !isLive), rows.Count(isLive => isLive)));
    }

    private static Task InsertCursorAsync(
        ScimAdapterContext context,
        int index,
        DateTimeOffset expiresAt,
        CancellationToken cancellationToken
    ) => ScimIndependentCommit.InsertAsync<ScimCursorReference>(
        context,
        [
            (nameof(ScimCursorReference.StorageKey), index
                .ToString(CultureInfo.InvariantCulture)
                .PadLeft(64, '0')),
            (nameof(ScimCursorReference.ExpiresUtcTicks), expiresAt.UtcTicks),
            (nameof(ScimCursorReference.ProtectedState), new byte[] { 1 }),
        ],
        cancellationToken);
}
