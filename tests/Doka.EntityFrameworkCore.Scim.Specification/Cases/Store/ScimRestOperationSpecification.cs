using System.Text.Json.Nodes;
using Doka.Scim.Protocol.Admission;
using Doka.Scim.Protocol.Conditions;
using Doka.Scim.Protocol.Patch;
using Doka.Scim.Protocol.Rest;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     REST requests through the transport-free entry, driven with hand-built suppliers and a real store, so that
///     key resolution, merge patches and idempotency run without HTTP.
/// </summary>
public abstract partial class ScimRestOperationSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimRestOperationSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PutOfANewKeyThenGet_CreatesTheUserAndReadsItsRecord(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var created = await ExecuteAsync(
            host,
            ScimHttpMethods.Put,
            "P-1",
            """{"login":"ada"}""",
            null,
            cancellationToken);

        // Act
        var read = await ExecuteAsync(host, ScimHttpMethods.Get, "P-1", null, null, cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.Created, created.Status);
        Assert.Equal(ScimHttpStatusCodes.Ok, read.Status);
        Assert.False(read.IsProblem);
        var record = Assert.IsType<JsonObject>(JsonNode.Parse(read.Body));
        Assert.Equal(
            "ada",
            record["login"]
                ?.GetValue<string>());

        Assert.Equal(
            "P-1",
            record["number"]
                ?.GetValue<string>());
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_MergePatchOfAnUnknownKey_AnswersA404Problem(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);

        // Act
        var outcome = await ExecuteAsync(
            host,
            ScimHttpMethods.Patch,
            "P-9",
            """{"display":"x"}""",
            null,
            cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.NotFound, outcome.Status);
        Assert.True(outcome.IsProblem);
        Assert.Equal("application/problem+json", outcome.ContentType);
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PostRetriedWithTheSameIdempotencyKey_ReplaysTheStatusWithTheRecord(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var first = await ExecuteAsync(
            host,
            ScimHttpMethods.Post,
            "P-2",
            """{"login":"bea"}""",
            "\"k\"",
            cancellationToken);

        // Act
        var retry = await ExecuteAsync(
            host,
            ScimHttpMethods.Post,
            "P-2",
            """{"login":"bea"}""",
            "\"k\"",
            cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.Created, first.Status);
        Assert.Equal(ScimHttpStatusCodes.Created, retry.Status);
        Assert.Equal(first.Body, retry.Body);
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PostReusingTheIdempotencyKeyForAnotherBody_Answers422(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await ExecuteAsync(host, ScimHttpMethods.Post, "P-2", """{"login":"bea"}""", "\"k\"", cancellationToken);

        // Act
        var reused = await ExecuteAsync(
            host,
            ScimHttpMethods.Post,
            "P-2",
            """{"login":"eve"}""",
            "\"k\"",
            cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.UnprocessableContent, reused.Status);
        Assert.True(reused.IsProblem);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReserveAsync_KeyBeforeItsExpiry_ReturnsTheHolderWithoutAnAnswer(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var scope = host.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IScimIdempotencyStore>();
        var key = new string('a', 64);
        var later = DateTimeOffset.UtcNow.AddHours(1);
        await store.ReserveAsync(key, Guid.NewGuid(), [1], later, cancellationToken);

        // Act
        var held = await store.ReserveAsync(key, Guid.NewGuid(), [2], later, cancellationToken);

        // Assert
        var entry = Assert.IsType<ScimIdempotencyEntry>(held);
        Assert.Equal([1], entry.Fingerprint.ToArray());
        Assert.Null(entry.Receipt);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReserveAsync_KeyPastItsExpiry_ReservesItAgain(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var scope = host.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IScimIdempotencyStore>();
        var key = new string('b', 64);
        await store.ReserveAsync(key, Guid.NewGuid(), [1], DateTimeOffset.UtcNow.AddHours(-1), cancellationToken);

        // Act
        var held = await store.ReserveAsync(
            key,
            Guid.NewGuid(),
            [2],
            DateTimeOffset.UtcNow.AddHours(1),
            cancellationToken);

        // Assert
        Assert.Null(held);
    }

    private static async Task<ScimRestOutcome> ExecuteAsync(
        ScimAdapterHost host,
        string method,
        string key,
        string? body,
        string? idempotencyKey,
        CancellationToken cancellationToken,
        ScimConditionFields? conditions = null,
        CreateGate? gate = null,
        Func<ScimProvisioningOperation, CancellationToken, Task>? before = null,
        ScimRestResource? resource = null
    )
    {
        await using var operation = host.Provider.CreateAsyncScope();
        var caller = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "client")], "channel"));
        var services = new ChannelServices(
            operation.ServiceProvider,
            before
            ?? (gate is null
                ? null
                : gate.PassAsync));

        var catalog = new ScimResourceCatalog([ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group]);
        var admission = new ScimLocalAdmission(new ScimAdmissionOptions(), TimeProvider.System);
        var request = new ScimRestRequest
        {
            Channel = ScimRestOperationValues.Channel,
            Resource = resource ?? ScimRestOperationValues.Users,
            Key = key,
            Method = method,
            CorrelationId = Guid.NewGuid(),
            Conditions = conditions ?? ScimConditionFields.None,
            IdempotencyKey = idempotencyKey is null
                ? null
                : [idempotencyKey],
            CheckContent = () => { },
            ReadBodyAsync = _ => Task.FromResult<ReadOnlyMemory<byte>>(Encoding.UTF8.GetBytes(body ?? "{}")),
            CreateContext = scimMethod => new ScimOperationContext(caller, services, scimMethod) { Catalog = catalog },
            Admission = () => admission,
            BodyLimits = _ => new ScimBodyLimits(64, ScimPatchParser.DefaultMaximumOperations, new ScimFilterLimits()),
            MaximumRequestTargetBytes = 8 * 1024,
            ResponseStarted = () => false,
        };

        return await ScimRestOperation.ExecuteAsync(request, cancellationToken);
    }

    /// <summary>The services of one channel request: the host's scope with the channel's decisions.</summary>
    private sealed class ChannelServices : IServiceProvider
    {
        private readonly Func<ScimProvisioningOperation, CancellationToken, Task>? _before;
        private readonly IServiceProvider _scope;

        internal ChannelServices(
            IServiceProvider scope,
            Func<ScimProvisioningOperation, CancellationToken, Task>? before
        )
        {
            _scope = scope;
            _before = before;
        }

        public object? GetService(
            Type serviceType
        ) => ScimTestChannels.IsChannelService(serviceType)
            ? ScimRestOperationValues.Channels.Value.GetService(serviceType)
            : serviceType == typeof(IScimProvisioningAccessResolver)
                ? new Access(_before)
                : serviceType == typeof(IDataProtectionProvider)
                    ? ScimRestOperationValues.Protection
                    : _scope.GetService(serviceType);
    }

    private sealed class Access : IScimProvisioningAccessResolver
    {
        private readonly Func<ScimProvisioningOperation, CancellationToken, Task>? _before;

        internal Access(
            Func<ScimProvisioningOperation, CancellationToken, Task>? before
        )
        {
            _before = before;
        }

        public async ValueTask<ScimProvisioningAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition resourceType,
            ScimProvisioningOperation operation,
            string? resourceId,
            CancellationToken cancellationToken
        )
        {
            if (_before is not null)
            {
                await _before(operation, cancellationToken);
            }

            return new ScimProvisioningAccess(
                ScimResourceOperationValues.Scope,
                ScimResourceOperationValues.ServiceBase,
                _ => true,
                (_, _) => true,
                (_, _) => true);
        }
    }
}
