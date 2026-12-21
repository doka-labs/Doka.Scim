using System.Text.Json.Nodes;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimSetDeliveryOperationSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_ImmediatePollWithoutPendingSets_ReturnsAnEmptySetsObjectAfterOneRound(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var channel = new Channel(host);
        var rounds = new Rounds([], 2);

        // Act
        var outcome = await channel.PollAsync(FeedId, """{"returnImmediately":true}""", rounds, cancellationToken);

        // Assert
        Assert.Single(rounds.Recorded);
        Assert.Equal(
            """{"sets":{}}""",
            Assert
                .IsType<JsonObject>(outcome.Result)
                .ToJsonString());
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_DefaultPollWithoutPendingSets_WaitsEveryRoundUntilThePollTimeout(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var channel = new Channel(host);
        var rounds = new Rounds([], 2);

        // Act
        var outcome = await channel.PollAsync(FeedId, "{}", rounds, cancellationToken);

        // Assert
        Assert.Equal(3, rounds.Recorded.Count);
        Assert.Empty(Sets(outcome));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_LongPollWhileASetIsPublished_ReturnsThatSetInTheNextRound(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var channel = new Channel(host);
        string? published = null;
        var rounds = new Rounds([], 3, async publisher => published = await publisher.PublishAsync(cancellationToken));

        // Act
        var outcome = await channel.PollAsync(FeedId, """{"returnImmediately":false}""", rounds, cancellationToken);

        // Assert
        Assert.Equal(2, rounds.Recorded.Count);
        Assert.Equal(
            Assert.IsType<string>(published),
            Assert.Single(Sets(outcome))
                .Key);
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_AcknowledgeOnlyPollWithoutPendingSets_WaitsUnlessItReturnsImmediately(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var channel = new Channel(host);
        var id = await channel.PublishAsync(cancellationToken);
        await channel.PollAsync(FeedId, """{"returnImmediately":true}""", cancellationToken);
        var immediate = new Rounds([], 2);
        var waiting = new Rounds([], 2);

        // Act
        var returned = await channel.PollAsync(
            FeedId,
            $$"""{"ack":["{{id}}"],"maxEvents":0,"returnImmediately":true}""",
            immediate,
            cancellationToken);

        var waited = await channel.PollAsync(
            FeedId,
            $$"""{"ack":["{{id}}"],"maxEvents":0,"returnImmediately":false}""",
            waiting,
            cancellationToken);

        // Assert
        Assert.Single(immediate.Recorded);
        Assert.Equal([id], immediate.Recorded[0].Acknowledged);
        Assert.Empty(Sets(returned));
        Assert.Equal(3, waiting.Recorded.Count);
        Assert.Equal([id], waiting.Recorded[0].Acknowledged);
        Assert.Empty(Sets(waited));
    }
}
