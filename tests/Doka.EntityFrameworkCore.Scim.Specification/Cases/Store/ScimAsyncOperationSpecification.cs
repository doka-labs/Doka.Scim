using Doka.Scim.Protocol.Async;
using Doka.Scim.Protocol.Conditions;
using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     Asynchronous single-resource writes through the transport-free entries, driven with a hand-built operation
///     context, the worker's executor and a real store, the way a file channel accepts and completes them.
/// </summary>
public abstract partial class ScimAsyncOperationSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const string Bob = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"bob"}
        """;

    private const string Route = "channel/Users";

    protected ScimAsyncOperationSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PostThatPrefersAnAsynchronousAnswer_IsAcceptedAndCompletedByTheExecutor(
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
        var accepted = await AcceptAsync(channel, ScimResourceOperationValues.RespondAsync, cancellationToken);
        await channel
            .Executor()
            .RunPassAsync(cancellationToken);

        var result = await ReadResultAsync(
            channel,
            accepted.Accepted?.Transaction,
            ScimHttpMethods.Get,
            cancellationToken);

        // Assert
        Assert.Equal(ScimResourceOperationAnswer.Accepted, accepted.Answer);
        var state = Assert.IsType<ScimAsyncAccepted>(accepted.Accepted);
        Assert.Equal(ScimResourceOperationValues.ServiceBase + "/AsyncResults/" + state.Transaction, state.Location);
        Assert.True(state.RespondAsync);
        Assert.Equal(ScimAsyncResultAnswer.Selected, result.Answer);
        Assert.Equal(ScimHttpStatusCodes.Ok, result.Status);
        Assert.NotNull(result.Modified);
        Assert.Equal(1, await CountUsersAsync(host, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PostWhoseAsynchronousGrantIsDenied_RunsNowAndLeavesNoOperation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        using var channel = new Channel(host.Provider, false);

        // Act
        var outcome = await AcceptAsync(channel, ScimResourceOperationValues.RespondAsync, cancellationToken);

        // Assert
        Assert.Equal(ScimResourceOperationAnswer.Write, outcome.Answer);
        Assert.Equal(ScimHttpStatusCodes.Created, outcome.Status);
        Assert.Null(outcome.Accepted);
        Assert.Equal(1, await CountUsersAsync(host, cancellationToken));
        Assert.Null(await FindPendingEndAsync(host, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunPassAsync_CallerMappedToAnotherChannelAfterAcceptance_CompletesAsTheAcceptedChannel(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        using var channel = new Channel(host.Provider, true);
        var tenant = ScimResourceOperationValues.Scope.TenantId;
        var services = new ServiceCollection();
        services.AddScimTestBudget();
        services.AddLogging();
        services.AddScimChannels(
            ScimResourceCatalog.Standard,
            channels =>
            {
                channels.Add(
                    new ScimChannel(
                        "writer",
                        ScimChannelKind.Scim,
                        ScimTestChannels.All,
                        [],
                        [ScimTestChannels.Full(ScimIdentityResourceTypes.User)]) { TenantId = tenant });

                channels.Add(
                    new ScimChannel(
                        "reader",
                        ScimChannelKind.Scim,
                        ScimChannelOperations.Read,
                        [],
                        [ScimTestChannels.Full(ScimIdentityResourceTypes.User)]) { TenantId = tenant });
            });

        var switching = new SwitchingChannel { Mapped = "writer" };
        services.AddSingleton<IScimChannelResolver>(switching);
        await using var provider = services.BuildServiceProvider();
        channel.Channels = provider;
        var accepted = await AcceptAsync(channel, ScimResourceOperationValues.RespondAsync, cancellationToken);
        switching.Mapped = "reader";

        // Act
        await channel
            .Executor()
            .RunPassAsync(cancellationToken);

        // Assert
        Assert.Equal(ScimResourceOperationAnswer.Accepted, accepted.Answer);
        Assert.Equal(1, await CountUsersAsync(host, cancellationToken));
    }

    private static async Task<ScimResourceOperationOutcome> AcceptAsync(
        Channel channel,
        string[] prefer,
        CancellationToken cancellationToken,
        string body = Bob,
        string method = ScimHttpMethods.Post,
        string? id = null
    )
    {
        await using var operation = channel.Root.CreateAsyncScope();
        var context =
            new ScimOperationContext(Channel.Principal(), channel.Wrap(operation.ServiceProvider), method)
            {
                Catalog = channel.Catalog,
            };

        var request = new ScimResourceOperationRequest
        {
            Type = ScimIdentityResourceTypes.User,
            Id = id,
            MediaType = "application/scim+json",
            Conditions = ScimConditionFields.None,
            Admission = channel.Admission,
            BodyLimits = _ => new ScimBodyLimits(64, ScimPatchParser.DefaultMaximumOperations, new ScimFilterLimits()),
            ReadSelection = () => (null, null),
            ReadBodyAsync = _ => Task.FromResult<ReadOnlyMemory<byte>>(Encoding.UTF8.GetBytes(body)),
            ResponseStarted = () => false,
            Async = channel.Async(prefer, Route),
        };

        return await ScimResourceOperation.ExecuteAsync(context, request, cancellationToken);
    }

    private static async Task<ScimAsyncResultOutcome> ReadResultAsync(
        Channel channel,
        string? transaction,
        string method,
        CancellationToken cancellationToken,
        string? index = null
    )
    {
        await using var operation = channel.Root.CreateAsyncScope();
        var context = new ScimOperationContext(
            Channel.Principal(),
            channel.Wrap(operation.ServiceProvider),
            ScimHttpMethods.Get);

        var request = new ScimAsyncResultRequest
        {
            Transaction = transaction ?? throw new InvalidOperationException("The write was not accepted."),
            Index = index,
            Method = method,
            Conditions = ScimConditionFields.None,
            Admission = () => channel.Admission,
            TransportQualifiedAsync = _ => Task.FromResult(false),
        };

        return await ScimAsyncResultOperation.ExecuteAsync(context, request, cancellationToken);
    }

    private static async Task<int> CountUsersAsync(
        ScimAdapterHost host,
        CancellationToken cancellationToken
    )
    {
        await using var read = host.Provider.CreateAsyncScope();

        return await read
            .ServiceProvider
            .GetRequiredService<ScimAdapterContext>()
            .Set<ScimUser>()
            .CountAsync(cancellationToken);
    }

    private static async Task<ScimAsyncPosition?> FindPendingEndAsync(
        ScimAdapterHost host,
        CancellationToken cancellationToken
    )
    {
        await using var read = host.Provider.CreateAsyncScope();

        return await read
            .ServiceProvider
            .GetRequiredService<IScimAsyncStore>()
            .FindPendingEndAsync(ScimAsyncStates.Any, cancellationToken);
    }

    /// <summary>Maps every caller to the channel the test names at the time of the call.</summary>
    private sealed class SwitchingChannel : IScimChannelResolver
    {
        internal required string Mapped { get; set; }

        public string ResolveChannelId(
            ClaimsPrincipal caller
        ) => Mapped;
    }
}
