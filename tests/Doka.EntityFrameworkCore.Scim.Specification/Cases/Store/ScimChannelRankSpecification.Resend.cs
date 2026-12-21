namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimChannelRankSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_HigherRankResendingAnIdenticalValue_TakesTheOrigin(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Ranked();
        var file = ScimChannelHarness.Scope(fields, "file");
        var id = ScimChannelHarness.Id(
            await ScimChannelHarness.CreateAsync(host, file, AliceEngineer, cancellationToken));

        // Act
        await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "scim"),
            id,
            Replace("title", "Engineer"),
            cancellationToken);

        // Assert
        Assert.Equal(
            ["title=scim", "userName=file"],
            await ScimChannelHarness.OriginsAsync(host, file, id, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_LowerRankAfterAHigherRankResentTheValue_RejectsADifferentValueWith403(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Ranked();
        var file = ScimChannelHarness.Scope(fields, "file");
        var id = ScimChannelHarness.Id(
            await ScimChannelHarness.CreateAsync(host, file, AliceEngineer, cancellationToken));

        await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "scim"),
            id,
            Replace("title", "Engineer"),
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => ScimChannelHarness.PatchAsync(
            host,
            file,
            id,
            Replace("title", "Manager"),
            cancellationToken));

        // Assert
        var rejected = Assert.IsType<ScimChannelRankRefusal>(failure);
        Assert.Equal(ScimHttpStatusCodes.Forbidden, rejected.Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_HigherRankResendingTheBody_TakesTheOriginsOfItsFields(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Ranked();
        var file = ScimChannelHarness.Scope(fields, "file");
        var id = ScimChannelHarness.Id(
            await ScimChannelHarness.CreateAsync(host, file, AliceEngineer, cancellationToken));

        // Act
        await ScimChannelHarness.ReplaceAsync(
            host,
            ScimChannelHarness.Scope(fields, "scim"),
            id,
            AliceEngineer,
            cancellationToken);

        // Assert
        Assert.Equal(
            ["title=scim", "userName=scim"],
            await ScimChannelHarness.OriginsAsync(host, file, id, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_EqualRankResendingAnIdenticalValue_TakesTheOrigin(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Equal();
        var first = ScimChannelHarness.Scope(fields, "first");
        var id = ScimChannelHarness.Id(
            await ScimChannelHarness.CreateAsync(host, first, AliceEngineer, cancellationToken));

        // Act
        await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "second"),
            id,
            Replace("title", "Engineer"),
            cancellationToken);

        // Assert
        Assert.Equal(
            ["title=second", "userName=first"],
            await ScimChannelHarness.OriginsAsync(host, first, id, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_LowerRankResendingAnIdenticalValue_KeepsTheOriginOfTheHigherRank(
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

        // Act
        await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "file"),
            id,
            Replace("title", "Engineer"),
            cancellationToken);

        // Assert
        Assert.Equal(
            ["title=scim", "userName=scim"],
            await ScimChannelHarness.OriginsAsync(host, scim, id, cancellationToken));
    }
}
