using Doka.Scim.Protocol.Rest;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimRestOperationSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_FinishedPost_StoresOnlyStatusAndResourceId(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);

        // Act
        await ExecuteAsync(
            host,
            ScimHttpMethods.Post,
            "P-2",
            """{"login":"bea.personal"}""",
            "\"client-key\"",
            cancellationToken);

        // Assert
        await using var scope = host.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ScimAdapterContext>();
        var row = Assert.Single(await ReadReceiptsAsync(context, cancellationToken));
        var user = await context
            .Set<ScimResourceRecord>()
            .SingleAsync(cancellationToken);

        Assert.Equal(ScimHttpStatusCodes.Created, row.Status);
        Assert.Equal(user.Id, row.ResourceId);
        Assert.Null(row.ProblemCode);
        Assert.Equal(64, row.StorageKey.Length);
        Assert.Equal(32, row.Fingerprint.Length);
        Assert.Equal(
            [
                nameof(ScimIdempotencyReservation.Claim),
                nameof(ScimIdempotencyReservation.ExpiresUtcTicks),
                nameof(ScimIdempotencyReservation.Fingerprint),
                nameof(ScimIdempotencyReservation.ProblemCode),
                nameof(ScimIdempotencyReservation.ResourceId),
                nameof(ScimIdempotencyReservation.Status),
                nameof(ScimIdempotencyReservation.StorageKey),
            ],
            Assert
                .IsType<IEntityType>(
                    context.Model.FindEntityType(typeof(ScimIdempotencyReservation)),
                    exactMatch: false)
                .GetProperties()
                .Select(property => property.Name)
                .Order(StringComparer.Ordinal)
                .ToArray());
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_RefusedPost_StoresOnlyStatusAndProblemCode(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);

        // Act
        await ExecuteAsync(
            host,
            ScimHttpMethods.Post,
            "P-2",
            """{"login":"bea","bea.personal":"x"}""",
            "\"client-key\"",
            cancellationToken);

        // Assert
        await using var scope = host.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ScimAdapterContext>();
        var row = Assert.Single(await ReadReceiptsAsync(context, cancellationToken));
        Assert.Equal(
            (ScimHttpStatusCodes.UnprocessableContent, null, ScimRestProblemCodes.InvalidRow),
            (row.Status, row.ResourceId, row.ProblemCode));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReserveAsync_ManyExpiredKeys_RemovesABoundedNumberAndKeepsLiveOnes(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var scope = host.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ScimAdapterContext>();
        var past = DateTimeOffset.UtcNow.AddHours(-1);
        for (var index = 0; index < ScimIndependentCommit.ExpiredRowsPerWrite + 5; index++)
        {
            await InsertAsync(context, index, past, cancellationToken);
        }

        await InsertAsync(context, 9999, DateTimeOffset.UtcNow.AddHours(1), cancellationToken);
        var store = scope.ServiceProvider.GetRequiredService<IScimIdempotencyStore>();

        // Act
        await store.ReserveAsync(
            new string('a', 64),
            Guid.NewGuid(),
            [1],
            DateTimeOffset.UtcNow.AddHours(1),
            cancellationToken);

        // Assert
        var keys = (await ReadReceiptsAsync(context, cancellationToken))
            .Select(row => row.StorageKey)
            .ToArray();

        Assert.Equal(7, keys.Length);
        Assert.Contains(Key(9999), keys);
        Assert.Contains(new string('a', 64), keys);
    }

    private static string Key(
        int index
    ) => index
        .ToString(CultureInfo.InvariantCulture)
        .PadLeft(64, '0');

    private static Task InsertAsync(
        ScimAdapterContext context,
        int index,
        DateTimeOffset expiresAt,
        CancellationToken cancellationToken
    ) => ScimIndependentCommit.InsertAsync<ScimIdempotencyReservation>(
        context,
        [
            (nameof(ScimIdempotencyReservation.StorageKey), Key(index)),
            (nameof(ScimIdempotencyReservation.Claim), new string('0', 32)),
            (nameof(ScimIdempotencyReservation.ExpiresUtcTicks), expiresAt.UtcTicks),
            (nameof(ScimIdempotencyReservation.Fingerprint), new byte[] { 1 }),
        ],
        cancellationToken);

    private static Task<List<ScimIdempotencyReservation>> ReadReceiptsAsync(
        ScimAdapterContext context,
        CancellationToken cancellationToken
    ) => context
        .Set<ScimIdempotencyReservation>()
        .AsNoTracking()
        .ToListAsync(cancellationToken);
}
