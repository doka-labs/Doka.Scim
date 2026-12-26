namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>What one lease of a pooled context leaves behind for the next one.</summary>
public abstract partial class EfScimStoreSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_LeaseAfterASuccessfulOne_WritesOnlyToItsOwnTenant(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var pool = await PooledHost.StartAsync(Server, databaseLevel, efLevel);
        var first = await CreateStore(pool.FirstContext)
            .CreateUserAsync(EfScimStoreValues.Scope, new ScimUserCreate("shared"), TestCancellationToken);

        var next = await pool.LeaseAgainAsync();
        var other = new ScimProvisioningScope("tenant-two", "source", "actor");

        // Act
        var second = await CreateStore(next)
            .CreateUserAsync(other, new ScimUserCreate("shared"), TestCancellationToken);

        // Assert
        Assert.Equal(pool.Instance, next.ContextId.InstanceId);
        Assert.Null(
            await CreateStore(next)
                .GetUserAsync(other, first.Id, TestCancellationToken));

        Assert.NotNull(
            await CreateStore(next)
                .GetUserAsync(EfScimStoreValues.Scope, first.Id, TestCancellationToken));

        Assert.NotEqual(first.Id, second.Id);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_LeaseAfterACanceledOne_KeepsNothingOfTheCanceledUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var pool = await PooledHost.StartAsync(Server, databaseLevel, efLevel);
        using var source = CancellationTokenSource.CreateLinkedTokenSource(TestCancellationToken);
        var cancel = CancelDuringTheMapping(source);
        var canceled = await Record.ExceptionAsync(() => CreateStore(pool.FirstContext, cancel)
            .CreateUserAsync(EfScimStoreValues.Scope, new ScimUserCreate("canceled"), source.Token));

        var next = await pool.LeaseAgainAsync();

        // Act
        var created = await CreateStore(next)
            .CreateUserAsync(EfScimStoreValues.Scope, new ScimUserCreate("canceled"), TestCancellationToken);

        // Assert
        Assert.IsType<OperationCanceledException>(canceled, exactMatch: false);
        Assert.Equal(pool.Instance, next.ContextId.InstanceId);
        Assert.Equal(
            created.Id,
            Assert.Single(
                    await next
                        .Set<ScimResourceRecord>()
                        .AsNoTracking()
                        .ToArrayAsync(TestCancellationToken))
                .Id);
    }

    /// <summary>Cancels the request while its user is staged.</summary>
    private static Mapping CancelDuringTheMapping(
        CancellationTokenSource source
    ) => new(async (_, _, _, token) =>
    {
        await source.CancelAsync();
        token.ThrowIfCancellationRequested();
    });
}
