namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimChannelRankSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_LowerRankAfterAHigherRankCleared_WritesTheEmptyField(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Ranked();
        var scim = ScimChannelHarness.Scope(fields, "scim");
        var id = ScimChannelHarness.Id(
            await ScimChannelHarness.CreateAsync(host, scim, AliceEngineer, cancellationToken));

        var cleared = await ScimChannelHarness.PatchAsync(host, scim, id, Remove("title"), cancellationToken);

        // Act
        var updated = await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "file"),
            id,
            Replace("title", "Manager"),
            cancellationToken);

        // Assert
        Assert.Null(ScimChannelHarness.Text(cleared, "title"));
        Assert.Equal("Manager", ScimChannelHarness.Text(updated, "title"));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_LowerRankAfterAWriteWithoutAChannelCleared_WritesTheEmptyField(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Ranked();
        var scim = ScimChannelHarness.Scope(fields, "scim");
        var id = ScimChannelHarness.Id(
            await ScimChannelHarness.CreateAsync(host, scim, AliceEngineer, cancellationToken));

        await ScimChannelHarness.PatchAsync(
            host,
            new ScimProvisioningScope(scim.TenantId, scim.SourceId, "host"),
            id,
            Remove("title"),
            cancellationToken);

        // Act
        var updated = await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "file"),
            id,
            Replace("title", "Manager"),
            cancellationToken);

        // Assert
        Assert.Equal("Manager", ScimChannelHarness.Text(updated, "title"));
    }
}
