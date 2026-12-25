using System.Text.Json.Nodes;
using Doka.Scim.Protocol.Async;
using Doka.Scim.Protocol.Events;
using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     What a completed operation leaves: a result for the client and a completion SET for the feed, each with its own
///     lifetime, and a directory for the parts of a Bulk request.
/// </summary>
public abstract partial class ScimAsyncOperationSpecification<TServer>
{
    private const string TwoUsers = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
        {"method":"POST","path":"/Users","bulkId":"b",
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"bob"}},
        {"method":"POST","path":"/Users","bulkId":"c",
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"dora"}}]}
        """;

    [Theory]
    [DatabaseLines]
    public async Task PurgeAsync_ResultWithAnUnreadCompletionEvent_KeepsTheEventForTheFeed(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        using var channel = new Channel(host.Provider, true, publishes: true);
        var transaction = await CompleteOneAsync(channel, cancellationToken);
        await using var scope = host.CreateScope();

        // Act
        var purged = await scope
            .ServiceProvider
            .GetRequiredService<IScimAsyncStore>()
            .PurgeAsync(DateTimeOffset.MaxValue, 10, cancellationToken);

        // Assert
        Assert.Equal(1, purged);
        var failure = await Record.ExceptionAsync(() => ReadResultAsync(
            channel,
            transaction,
            ScimHttpMethods.Get,
            cancellationToken));

        Assert.Equal(
            ScimHttpStatusCodes.Gone,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);

        Assert.Single(await DrainCompletionsAsync(scope.ServiceProvider, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task PurgeAsync_AcknowledgedCompletionEvent_KeepsTheResultAndAPendingOperation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        using var channel = new Channel(host.Provider, true, publishes: true);
        var transaction = await CompleteOneAsync(channel, cancellationToken);
        var pending = await AcceptOneAsync(channel, Dora, cancellationToken);
        await using var scope = host.CreateScope();
        await DrainCompletionsAsync(scope.ServiceProvider, cancellationToken);

        // Act
        var purged = await scope
            .ServiceProvider
            .GetRequiredService<IScimSetStore>()
            .PurgeAsync(TimeSpan.Zero, 10, cancellationToken);

        // Assert
        Assert.Equal(1, purged);
        Assert.Equal("201", Status(await ReadCompletionAsync(channel, transaction, cancellationToken)));
        var waiting = await ReadResultAsync(channel, pending, ScimHttpMethods.Get, cancellationToken);
        Assert.Equal(ScimAsyncResultAnswer.Pending, waiting.Answer);
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_BulkRequestThatPrefersAnAsynchronousAnswer_NamesThePartsInADirectory(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        using var channel = new Channel(host.Provider, true);

        // Act
        var outcome = await AcceptBulkAsync(channel, cancellationToken);

        // Assert
        Assert.Equal(ScimBulkOperationAnswer.Accepted, outcome.Answer);
        var accepted = Assert.IsType<ScimAsyncAccepted>(outcome.Accepted);
        var directory = Assert.IsType<string>(accepted.Directory);
        Assert.StartsWith(directory + "/", accepted.Location, StringComparison.Ordinal);
        Assert.Equal(2, (await DirectoryItemsAsync(channel, directory, cancellationToken)).Length);
        var part = await ReadPartAsync(channel, directory, 1, cancellationToken);
        Assert.Equal(ScimAsyncResultAnswer.Pending, part.Answer);
    }

    [Theory]
    [DatabaseLines]
    public async Task RunPassAsync_AcceptedBulkRequest_CompletesEachPartOfItsDirectory(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        using var channel = new Channel(host.Provider, true);
        var outcome = await AcceptBulkAsync(channel, cancellationToken);
        var directory = outcome.Accepted?.Directory
            ?? throw new InvalidOperationException("The Bulk request has no directory.");

        // Act
        await channel
            .Executor()
            .RunPassAsync(cancellationToken);

        // Assert
        Assert.Equal(
            ScimAsyncResultAnswer.Selected,
            (await ReadPartAsync(channel, directory, 0, cancellationToken)).Answer);

        Assert.Equal(
            ScimAsyncResultAnswer.Selected,
            (await ReadPartAsync(channel, directory, 1, cancellationToken)).Answer);

        Assert.Equal(["bob", "dora"], (await UserNamesAsync(host, cancellationToken)).Order(StringComparer.Ordinal));
    }

    private static async Task<string> CompleteOneAsync(
        Channel channel,
        CancellationToken cancellationToken
    )
    {
        var transaction = await AcceptOneAsync(channel, Bob, cancellationToken);
        await channel
            .Executor()
            .RunPassAsync(cancellationToken);

        return transaction;
    }

    private static Task<IReadOnlyList<ScimSetItem>> DrainCompletionsAsync(
        IServiceProvider services,
        CancellationToken cancellationToken
    ) => ScimSetFeedDrain.DeliverAllAsync(
        services.GetRequiredService<IScimSetStore>(),
        Authority.CompletionFeed,
        cancellationToken);

    private static async Task<ScimBulkOperationOutcome> AcceptBulkAsync(
        Channel channel,
        CancellationToken cancellationToken
    )
    {
        await using var operation = channel.Root.CreateAsyncScope();
        var context = new ScimOperationContext(
            Channel.Principal(),
            channel.Wrap(operation.ServiceProvider),
            ScimHttpMethods.Post) { Catalog = channel.Catalog };

        var request = new ScimBulkOperationRequest
        {
            IsPost = true,
            Admission = () => channel.Admission,
            BodyLimits = _ => new ScimBodyLimits(64, ScimPatchParser.DefaultMaximumOperations, new ScimFilterLimits()),
            ReadSelection = _ => (null, null),
            ReadBodyAsync = (_, _) => Task.FromResult<ReadOnlyMemory<byte>>(Encoding.UTF8.GetBytes(TwoUsers)),
            ResponseStarted = () => false,
            TransportQualifiedAsync = _ => Task.FromResult(false),
            Async = channel.Async(ScimResourceOperationValues.RespondAsync, Route),
        };

        return await ScimBulkOperation.ExecuteAsync(context, request, cancellationToken);
    }

    private static Task<ScimAsyncResultOutcome> ReadPartAsync(
        Channel channel,
        string directory,
        int index,
        CancellationToken cancellationToken
    ) => ReadResultAsync(
        channel,
        directory[(directory.LastIndexOf('/') + 1)..],
        ScimHttpMethods.Get,
        cancellationToken,
        index.ToString(CultureInfo.InvariantCulture));

    private static async Task<JsonNode?[]> DirectoryItemsAsync(
        Channel channel,
        string directory,
        CancellationToken cancellationToken
    )
    {
        var result = await ReadResultAsync(
            channel,
            directory[(directory.LastIndexOf('/') + 1)..],
            ScimHttpMethods.Get,
            cancellationToken);

        var body = result.Representation?.Body
            ?? throw new InvalidOperationException("The Bulk request has no readable directory.");

        return JsonNode
                .Parse(body)?["linkset"]?[0]?["item"]
                ?.AsArray()
                .ToArray()
            ?? [];
    }
}
