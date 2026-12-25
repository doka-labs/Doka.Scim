using Doka.AspNetCore.Scim.Credentials;
using Doka.EntityFrameworkCore.Scim.Specification.Infrastructure;
using Doka.Scim.Protocol.Credentials;
using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimCustomAttributeSpecification<TServer>
{
    [Theory]
    [DatabaseLines(ScimMutability.ReadWrite)]
    [DatabaseLines(ScimMutability.WriteOnly)]
    [DatabaseLines(ScimMutability.Immutable)]
    public async Task PatchAsync_PrimaryPatchWithAFailingSelector_Returns400(
        int databaseLevel,
        int efLevel,
        ScimMutability mutability
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PrimaryLab.StartAsync(DemoOptions(database), mutability, cancellationToken);

        // Act
        var error = await lab.TryUpdateAsync(lab.Scope, PrimaryLab.Remove, PrimaryLab.Promote, PrimaryLab.MissingRoute);

        // Assert
        Assert.Equal(
            400,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines(ScimMutability.ReadWrite)]
    [DatabaseLines(ScimMutability.WriteOnly)]
    [DatabaseLines(ScimMutability.Immutable)]
    public async Task PatchAsync_PrimaryPatchWithAFailingSelector_KeepsTheStoredPrimaryAndTheRevision(
        int databaseLevel,
        int efLevel,
        ScimMutability mutability
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PrimaryLab.StartAsync(DemoOptions(database), mutability, cancellationToken);

        // Act
        await lab.TryUpdateAsync(lab.Scope, PrimaryLab.Remove, PrimaryLab.Promote, PrimaryLab.MissingRoute);

        // Assert
        Assert.True(
            (await lab.ReadFieldsAsync())["/routes/1/Primary"]
            .GetBoolean());

        Assert.Equal(lab.Original.Revision, await lab.ReadRevisionAsync());
    }

    [Theory]
    [DatabaseLines(ScimMutability.ReadWrite)]
    [DatabaseLines(ScimMutability.WriteOnly)]
    [DatabaseLines(ScimMutability.Immutable)]
    public async Task PatchAsync_PrimaryWithoutTheRightToWriteIt_Returns403(
        int databaseLevel,
        int efLevel,
        ScimMutability mutability
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PrimaryLab.StartAsync(DemoOptions(database), mutability, cancellationToken);
        var writer = lab.Scope.WithWritePolicy((_, path) => !path.Equals(
            "routes.Primary",
            StringComparison.OrdinalIgnoreCase));

        // Act
        var error = await lab.TryUpdateAsync(writer, PrimaryLab.Promote);

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines(ScimMutability.ReadWrite)]
    [DatabaseLines(ScimMutability.WriteOnly)]
    public async Task PatchAsync_MutablePrimaryDemotedRemovedAndAdded_HidesThePrimaryFromTheResponse(
        int databaseLevel,
        int efLevel,
        ScimMutability mutability
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PrimaryLab.StartAsync(DemoOptions(database), mutability, cancellationToken);

        // Act
        var saved = await lab.UpdateAsync(lab.Scope, PrimaryLab.Remove, PrimaryLab.Promote, PrimaryLab.Add);

        // Assert
        Assert.DoesNotContain("primary", saved.Resource.GetRawText(), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [DatabaseLines(ScimMutability.ReadWrite)]
    [DatabaseLines(ScimMutability.WriteOnly)]
    public async Task PatchAsync_MutablePrimaryDemotedRemovedAndAdded_StoresOnlyTheLastPrimary(
        int databaseLevel,
        int efLevel,
        ScimMutability mutability
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PrimaryLab.StartAsync(DemoOptions(database), mutability, cancellationToken);

        // Act
        await lab.UpdateAsync(lab.Scope, PrimaryLab.Remove, PrimaryLab.Promote, PrimaryLab.Add);

        // Assert
        var stored = await lab.ReadFieldsAsync();
        Assert.Equal(3, stored.Count);
        Assert.False(
            stored["/routes/0/Primary"]
                .GetBoolean());

        Assert.False(
            stored["/routes/1/Primary"]
                .GetBoolean());

        Assert.True(
            stored["/routes/2/Primary"]
                .GetBoolean());
    }

    [Theory]
    [DatabaseLines(ScimMutability.Immutable)]
    public async Task PatchAsync_ImmutablePrimaryMovedWhileItsOwnerStays_Returns400Mutability(
        int databaseLevel,
        int efLevel,
        ScimMutability mutability
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PrimaryLab.StartAsync(DemoOptions(database), mutability, cancellationToken);

        // Act
        var error = await lab.TryUpdateAsync(lab.Scope, PrimaryLab.Remove, PrimaryLab.Promote);

        // Assert
        var rejected = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, "mutability"), (rejected.Status, rejected.ScimType));
    }

    [Theory]
    [DatabaseLines(ScimMutability.Immutable)]
    public async Task PatchAsync_ImmutablePrimaryMovedWhileItsOwnerStays_KeepsBothStoredFlags(
        int databaseLevel,
        int efLevel,
        ScimMutability mutability
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PrimaryLab.StartAsync(DemoOptions(database), mutability, cancellationToken);

        // Act
        await lab.TryUpdateAsync(lab.Scope, PrimaryLab.Remove, PrimaryLab.Promote);

        // Assert
        Assert.Equal(2, (await lab.ReadFieldsAsync()).Count);
    }

    [Theory]
    [DatabaseLines(ScimMutability.Immutable)]
    public async Task PatchAsync_ImmutablePrimaryWhoseOwnerIsRemoved_MovesThePrimary(
        int databaseLevel,
        int efLevel,
        ScimMutability mutability
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PrimaryLab.StartAsync(DemoOptions(database), mutability, cancellationToken);

        // Act
        await lab.UpdateAsync(lab.Scope, """{"op":"remove","path":"routes[value eq \"old\"]"}""", PrimaryLab.Promote);

        // Assert
        var remaining = await lab.ReadFieldsAsync();
        Assert.False(
            remaining["/routes/0/Primary"]
                .GetBoolean());

        Assert.True(
            remaining["/routes/1/Primary"]
                .GetBoolean());
    }

    /// <summary>
    /// Channels whose routes carry a never-returned primary flag of the mutability of the case, kept in the private
    /// envelope; each patch runs on a context of its own.
    /// </summary>
    private sealed class PrimaryLab : IAsyncDisposable
    {
        internal const string Promote = """{"op":"replace","path":"routes[value eq \"next\"].primary","value":true}""";
        internal const string Remove = """{"op":"remove","path":"routes[value eq \"spare\"]"}""";
        internal const string Add = """{"op":"add","path":"routes","value":[{"value":"last","primary":true}]}""";

        internal const string MissingRoute =
            """{"op":"replace","path":"routes[value eq \"absent\"].value","value":"no"}""";

        private readonly CancellationToken _cancellationToken;
        private readonly DbContext _observer;

        private readonly DbContextOptions _options;
        private readonly ScimCustomAttributeProtection _protection = new(new ScimRetainedKeyRing());
        private readonly ScimResourceTypeDefinition _type;
        private ScimResourceSnapshot? _original;

        private PrimaryLab(
            DbContextOptions options,
            ScimMutability mutability,
            CancellationToken cancellationToken
        )
        {
            _options = options;
            _cancellationToken = cancellationToken;
            _observer = new DbContext(options);
            Scope = new ScimProvisioningScope("tenant", mutability.ToString(), "writer");
            _type = new ScimResourceTypeDefinition(
                "Channels",
                "/Channels",
                new ScimSchemaDefinition(
                    "urn:example:channels",
                    "Channels",
                    [
                        new ScimAttributeDefinition(
                            "routes",
                            ScimAttributeType.Complex,
                            multiValued: true,
                            subAttributes:
                            [
                                new ScimAttributeDefinition("value", ScimAttributeType.Text),
                                new ScimAttributeDefinition(
                                    "Primary",
                                    ScimAttributeType.Boolean,
                                    mutability: mutability,
                                    returned: ScimReturned.Never),
                            ]),
                    ]));
        }

        internal ScimProvisioningScope Scope { get; }

        internal ScimResourceSnapshot Original => _original
            ?? throw new InvalidOperationException("The channels were not created.");

        private string Id => Original
                .Resource
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The channels have no id.");

        public ValueTask DisposeAsync() => _observer.DisposeAsync();

        internal static async Task<PrimaryLab> StartAsync(
            DbContextOptions options,
            ScimMutability mutability,
            CancellationToken cancellationToken
        )
        {
            var lab = new PrimaryLab(options, mutability, cancellationToken);
            await lab._observer.Database.EnsureCreatedAsync(cancellationToken);
            var seed = ScimResourceInputValidator.Parse(
                ("""{"schemas":["urn:example:channels"],"routes":[{"value":"spare","primary":false},"""u8
                    + """{"value":"old","primary":true},{"value":"next"}]}"""u8).ToArray(),
                lab._type);

            lab._original = await lab
                .Writer(lab._observer)
                .CreateAsync(lab.Scope, lab._type, seed, cancellationToken);

            return lab;
        }

        internal async Task<ScimResourceSnapshot> UpdateAsync(
            ScimProvisioningScope access,
            params string[] operations
        )
        {
            var body = """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
                + string.Join(',', operations)
                + "]}";

            await using var transaction = new DbContext(_options);

            return await Writer(transaction)
                .PatchAsync(
                    access,
                    _type,
                    Id,
                    ScimPatchParser.Parse(Encoding.UTF8.GetBytes(body), _type),
                    null,
                    _cancellationToken);
        }

        internal async Task<Exception?> TryUpdateAsync(
            ScimProvisioningScope access,
            params string[] operations
        ) => await Record.ExceptionAsync(() => UpdateAsync(access, operations));

        internal async Task<long> ReadRevisionAsync()
        {
            var channels = await Writer(_observer)
                    .GetAsync(Scope, _type, Id, _cancellationToken)
                ?? throw new InvalidOperationException("The channels are missing.");

            return channels.Revision;
        }

        /// <summary>Opens the private envelope of the channels into its stored fields.</summary>
        internal async Task<Dictionary<string, JsonElement>> ReadFieldsAsync()
        {
            var id = Id;
            var scope = Scope;
            var key = await _observer
                .Set<ScimResourceRecord>()
                .Where(item => item.TenantId == scope.TenantId && item.SourceId == scope.SourceId && item.Id == id)
                .Select(item => item.StorageKey)
                .SingleAsync(_cancellationToken);

            var row = await _observer
                .Set<ScimPrivateAttributeRecord>()
                .AsNoTracking()
                .SingleAsync(item => item.StorageKey == key, _cancellationToken);

            var binding = new ScimCustomAttributeBinding(scope.TenantId, scope.SourceId, id, _type.BaseSchema.Id);

            var plain = _protection.Unprotect(binding, row.Envelope);

            return JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(plain)
                ?? throw new InvalidOperationException("The envelope holds no fields.");
        }

        private EfScimStore<DbContext> Writer(
            DbContext db
        ) => new(db, new ScimUserNamePreparation(), TimeProvider.System, [], customProtection: _protection);
    }
}
