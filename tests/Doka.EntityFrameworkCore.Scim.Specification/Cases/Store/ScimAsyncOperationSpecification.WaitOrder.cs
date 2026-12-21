using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAsyncOperationSpecification<TServer>
{
    private const string BulkUser = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
        {"method":"POST","path":"/Users","bulkId":"u",
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"carol"}}]}
        """;

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PostWaitingForItsCompletion_WaitsOneStepBeforeItsFirstRead(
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
        var outcome = await AcceptAsync(channel, ScimResourceOperationValues.WaitOneSecond, cancellationToken);

        // Assert
        Assert.Equal(ScimResourceOperationAnswer.Accepted, outcome.Answer);
        Assert.Equal(TimeSpan.FromMilliseconds(50), channel.Admission.Reads[0]);
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_BulkWaitingForItsCompletion_ReadsBeforeItsFirstStep(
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
        var outcome = await AcceptBulkAsync(channel, ScimResourceOperationValues.WaitOneSecond, cancellationToken);

        // Assert
        Assert.Equal(ScimBulkOperationAnswer.Accepted, outcome.Answer);
        Assert.Equal(TimeSpan.Zero, channel.Admission.Reads[0]);
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_ResultDeletedByAnUnidentifiedCaller_RejectsWith404BeforeTheMethodCheck(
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
        var failure = await Record.ExceptionAsync(() => ReadResultAsync(
            channel,
            "0123456789abcdef0123456789abcdef",
            ScimHttpMethods.Delete,
            cancellationToken));

        // Assert
        var rejected = Assert.IsType<ScimProtocolException>(failure);
        Assert.Equal(ScimHttpStatusCodes.NotFound, rejected.Status);
    }

    private static async Task<ScimBulkOperationOutcome> AcceptBulkAsync(
        Channel channel,
        string[] prefer,
        CancellationToken cancellationToken
    )
    {
        await using var operation = channel.Root.CreateAsyncScope();
        var context = new ScimOperationContext(
            Channel.Principal(),
            channel.Wrap(operation.ServiceProvider),
            ScimHttpMethods.Post);

        var request = new ScimBulkOperationRequest
        {
            IsPost = true,
            Admission = () => channel.Admission,
            BodyLimits = _ => new ScimBodyLimits(64, ScimPatchParser.DefaultMaximumOperations, new ScimFilterLimits()),
            ReadSelection = _ => (null, null),
            ReadBodyAsync = (_, _) => Task.FromResult<ReadOnlyMemory<byte>>(Encoding.UTF8.GetBytes(BulkUser)),
            ResponseStarted = () => false,
            TransportQualifiedAsync = () => Task.FromResult(false),
            Async = channel.Async(prefer, "channel/Bulk"),
        };

        return await ScimBulkOperation.ExecuteAsync(context, request, cancellationToken);
    }
}
