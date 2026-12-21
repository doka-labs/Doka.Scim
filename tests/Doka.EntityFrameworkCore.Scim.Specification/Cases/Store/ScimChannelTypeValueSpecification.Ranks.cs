namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimChannelTypeValueSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_LowerRankOnAnElementTypeOfAHigherRank_RejectsWith403(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = RankedFields();
        var id = await CreateAsync(host, fields, Alice, cancellationToken);
        await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "hi"),
            id,
            Operation("replace", Work + ".value", "\"b@work.example\""),
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "lo"),
            id,
            Operation("replace", Work + ".value", "\"c@work.example\""),
            cancellationToken));

        // Assert
        Assert.Equal(
            ScimHttpStatusCodes.Forbidden,
            Assert.IsType<ScimChannelRankRefusal>(failure)
                .Status);

        Assert.Contains("work=b@work.example", await StoredAsync(host, fields, id, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_LowerRankOnAnotherElementType_WritesThatType(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = RankedFields();
        var id = await CreateAsync(host, fields, Alice, cancellationToken);
        await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "hi"),
            id,
            Operation("replace", Work + ".value", "\"b@work.example\""),
            cancellationToken);

        // Act
        await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "lo"),
            id,
            Operation("replace", Home + ".value", "\"b@home.example\""),
            cancellationToken);

        // Assert
        Assert.Equal(
            ["home=b@home.example", "other=a@other.example", "work=b@work.example"],
            await StoredAsync(host, fields, id, cancellationToken));
    }

    /// <summary>
    ///     Channel hi writes work emails with rank 2; channel lo writes work emails with rank 1 and home emails alone.
    /// </summary>
    private static ScimTestChannelFields RankedFields() => new ScimTestChannelFields()
        .With("all", ["*"])
        .WithGrants("hi", ["userName", Work], [Work], (Work, 2))
        .WithGrants("lo", ["userName", Work, Home], [Work, Home], (Work, 1), (Home, 1));
}
