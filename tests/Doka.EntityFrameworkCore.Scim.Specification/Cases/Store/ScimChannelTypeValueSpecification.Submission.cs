namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>A PATCH moves only the origin of the type values its operations address.</summary>
public abstract partial class ScimChannelTypeValueSpecification<TServer>
{
    [Theory]
    [DatabaseLines("replace", Work + ".value", "\"b@work.example\"", "a", "a", "b")]
    [DatabaseLines("add", "emails", """[{"type":"work","value":"b@work.example"}]""", "a", "a", "b")]
    [DatabaseLines("add", "emails", """[{"type":"home","value":"a@home.example"}]""", "b", "a", "a")]
    [DatabaseLines("add", "emails", """[{"type":"home","value":"b@home.example","primary":true}]""", "b", "a", "a")]
    [DatabaseLines(
        "replace",
        "emails",
        """
        [{"type":"other","value":"a@other.example"},{"type":"work","value":"a@work.example"},
        {"type":"home","value":"a@home.example"}]
        """,
        "b",
        "b",
        "b")]
    public async Task PatchAsync_OneTypeValueOfAnEqualRank_LeavesTheOriginOfTheOthers(
        int databaseLevel,
        int efLevel,
        string op,
        string path,
        string value,
        string home,
        string other,
        string work
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Writers(1);
        var a = ScimChannelHarness.Scope(fields, "a");
        var id = ScimChannelHarness.Id(await ScimChannelHarness.CreateAsync(host, a, Alice, cancellationToken));

        // Act
        await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "b"),
            id,
            Operation(op, path, value),
            cancellationToken);

        // Assert
        Assert.Equal(
            [Home + "=" + home, Other + "=" + other, Work + "=" + work, "userName=a"],
            await ScimChannelHarness.OriginsAsync(host, a, id, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_HigherRankOnOneTypeValue_LeavesTheOthersToTheLowerRank(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Writers(2);
        var a = ScimChannelHarness.Scope(fields, "a");
        var id = ScimChannelHarness.Id(await ScimChannelHarness.CreateAsync(host, a, Alice, cancellationToken));
        await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "b"),
            id,
            Operation("replace", Work + ".value", "\"b@work.example\""),
            cancellationToken);

        // Act
        await ScimChannelHarness.PatchAsync(
            host,
            a,
            id,
            Operation("replace", Home + ".value", "\"a2@home.example\""),
            cancellationToken);

        // Assert
        Assert.Equal(
            [Home + "=a", Other + "=a", Work + "=b", "userName=a"],
            await ScimChannelHarness.OriginsAsync(host, a, id, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_OwnElementBecomesPrimary_LeavesTheOriginOfTheDemotedElement(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Writers(1);
        var a = ScimChannelHarness.Scope(fields, "a");
        var id = ScimChannelHarness.Id(await ScimChannelHarness.CreateAsync(host, a, Alice, cancellationToken));
        await ScimChannelHarness.PatchAsync(
            host,
            a,
            id,
            Operation("replace", Work + ".primary", "true"),
            cancellationToken);

        // Act
        await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "b"),
            id,
            Operation("replace", Home + ".primary", "true"),
            cancellationToken);

        // Assert
        Assert.Equal(
            [Home + "=b", Other + "=a", Work + "=a", "userName=a"],
            await ScimChannelHarness.OriginsAsync(host, a, id, cancellationToken));
    }

    /// <summary>Channel a writes emails with rank 1 and channel b with the given rank.</summary>
    private static ScimTestChannelFields Writers(
        int rank
    ) => new ScimTestChannelFields()
        .With("a", ["*"], ("emails", 1))
        .With("b", ["*"], ("emails", rank));
}
