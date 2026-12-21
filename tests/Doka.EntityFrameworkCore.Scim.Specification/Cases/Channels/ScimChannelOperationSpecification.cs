using Doka.Scim.Protocol.Conditions;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     Channel selection, the operation gate and host narrowing through the transport-free entry, as a file or REST
///     channel calls it.
/// </summary>
public abstract partial class ScimChannelOperationSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const string Alice = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice","displayName":"Alice",
        "title":"Boss","nickName":"Al"}
        """;

    private const ScimChannelOperations Writes = ScimChannelOperations.Read
        | ScimChannelOperations.Create
        | ScimChannelOperations.Replace
        | ScimChannelOperations.Patch;

    protected ScimChannelOperationSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PatchOnAChannelWithPatch_ChangesTheGrantedField(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var rig = ScimChannelRig.Start(host, [Crm(Writes)]);
        var id = await rig.CreateAsync(Alice, cancellationToken);

        // Act
        var outcome = await rig.ExecuteAsync(
            ScimChannelRig.Caller("crm"),
            ScimHttpMethods.Patch,
            id,
            ScimChannelRig.Replace("displayName", "Renamed"),
            cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.Ok, outcome.Status);
        Assert.Equal("Renamed", await rig.ReadAsync(id, "displayName", cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PatchOnAChannelWithoutPatch_RejectsWith403AndKeepsTheField(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var rig = ScimChannelRig.Start(
            host,
            [Crm(ScimChannelOperations.Read | ScimChannelOperations.Replace)]);

        var id = await rig.CreateAsync(Alice, cancellationToken);

        // Act
        var status = await rig.RejectAsync(
            ScimChannelRig.Caller("crm"),
            ScimHttpMethods.Patch,
            id,
            ScimChannelRig.Replace("displayName", "Renamed"),
            cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.Forbidden, status);
        Assert.Equal("Alice", await rig.ReadAsync(id, "displayName", cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_DeleteOnAChannelWithoutDelete_RejectsWith403BeforeTheObjectLookup(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var rig = ScimChannelRig.Start(host, [Crm(Writes)]);

        // Act
        var status = await rig.RejectAsync(
            ScimChannelRig.Caller("crm"),
            ScimHttpMethods.Delete,
            "unknown",
            string.Empty,
            cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.Forbidden, status);
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PatchOfAMissingUser_RejectsWith404(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var rig = ScimChannelRig.Start(host, [Crm(Writes)]);

        // Act
        var status = await rig.RejectAsync(
            ScimChannelRig.Caller("crm"),
            ScimHttpMethods.Patch,
            "unknown",
            ScimChannelRig.Replace("displayName", "Renamed"),
            cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.NotFound, status);
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_CallerMatchingTwoChannels_RejectsWith403AndLogsTheConflict(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var caller = new ClaimsPrincipal(
            new ClaimsIdentity(
                [new Claim(ScimChannelRig.ClientClaim, "crm"), new Claim(ScimChannelRig.ClientClaim, "hr")],
                ScimChannelRig.Scheme));

        // WHY: The second channel only reads, so the two channels need no ranks for a shared field.
        await using var rig = ScimChannelRig.Start(
            host,
            [Crm(Writes), ScimChannelRig.Channel("hr", ScimChannelOperations.Read, ScimChannelRig.Read, [])]);

        var id = await rig.CreateAsync(Alice, cancellationToken);

        // Act
        var status = await rig.RejectAsync(caller, ScimHttpMethods.Get, id, string.Empty, cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.Forbidden, status);
        Assert.Contains(4040, rig.Events);
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_CallerWithoutMatchMappedByCode_RunsAsTheCodeChannel(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var rig = ScimChannelRig.Start(
            host,
            [Crm(Writes)],
            services => services.AddSingleton<IScimChannelResolver>(new CodeResolver("crm")));

        var id = await rig.CreateAsync(Alice, cancellationToken);

        // Act
        var outcome = await rig.ExecuteAsync(
            ScimChannelRig.Caller("unmapped"),
            ScimHttpMethods.Patch,
            id,
            ScimChannelRig.Replace("displayName", "Renamed"),
            cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.Ok, outcome.Status);
        Assert.Equal("Renamed", await rig.ReadAsync(id, "displayName", cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_CallerWithoutMatchAndNoCodeChannel_RejectsWith403AndLogsIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var rig = ScimChannelRig.Start(
            host,
            [Crm(Writes)],
            services => services.AddSingleton<IScimChannelResolver>(new CodeResolver(null)));

        var id = await rig.CreateAsync(Alice, cancellationToken);

        // Act
        var status = await rig.RejectAsync(
            ScimChannelRig.Caller("unmapped"),
            ScimHttpMethods.Get,
            id,
            string.Empty,
            cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.Forbidden, status);
        Assert.Contains(4041, rig.Events);
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_ExplicitChannelWithoutCallerClaims_RunsAsTheNamedChannel(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var rig = ScimChannelRig.Start(host, [Crm(Writes)]);
        var id = await rig.CreateAsync(Alice, cancellationToken);
        var job = new ClaimsPrincipal(new ClaimsIdentity([], "file-job"));

        // Act
        var outcome = await rig.ExecuteAsync(
            job,
            ScimHttpMethods.Patch,
            id,
            ScimChannelRig.Replace("displayName", "Imported"),
            cancellationToken,
            "crm");

        // Assert
        Assert.Equal(ScimHttpStatusCodes.Ok, outcome.Status);
        Assert.Equal("Imported", await rig.ReadAsync(id, "displayName", cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PostOfAChannelThatOnlyCreates_Returns201WithTheIdAndLocationOnly(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var rig = ScimChannelRig.Start(
            host,
            [ScimChannelRig.Channel("file", ScimChannelOperations.Create, [], ["userName", "displayName"])]);

        // Act
        var outcome = await rig.ExecuteAsync(
            ScimChannelRig.Caller("file"),
            ScimHttpMethods.Post,
            null,
            Alice,
            cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.Created, outcome.Status);
        var representation = Assert.IsType<ScimSelectedRepresentation>(outcome.Representation);
        using var document = JsonDocument.Parse(representation.Body);
        var id = document
            .RootElement
            .GetProperty("id")
            .GetString();

        Assert.Equal("https://scim.example/scim/Users/" + id, outcome.Location);
        Assert.False(document.RootElement.TryGetProperty("userName", out _));
        Assert.False(document.RootElement.TryGetProperty("displayName", out _));
    }

    private static ScimChannel Crm(
        ScimChannelOperations operations
    ) => ScimChannelRig.Channel("crm", operations, ScimChannelRig.Read, ScimChannelRig.Write);

    private sealed class CodeResolver : IScimChannelResolver
    {
        private readonly string? _channel;

        internal CodeResolver(
            string? channel
        )
        {
            _channel = channel;
        }

        public string? ResolveChannelId(
            ClaimsPrincipal caller
        ) => _channel;
    }
}
