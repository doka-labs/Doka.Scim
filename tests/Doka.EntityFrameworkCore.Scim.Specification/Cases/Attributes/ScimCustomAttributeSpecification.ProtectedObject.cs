using Doka.AspNetCore.Scim.Credentials;
using Doka.EntityFrameworkCore.Scim.Specification.Infrastructure;
using Doka.Scim.Protocol.Credentials;
using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimCustomAttributeSpecification<TServer>
{
    [Theory]
    [DatabaseLines("add")]
    [DatabaseLines("replace")]
    public async Task PatchAsync_ObjectWithoutTheRightToWriteTheIssuer_AdvancesTheRevisionAndHidesTheObject(
        int databaseLevel,
        int efLevel,
        string operation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ObjectLab.StartAsync(DemoOptions(database), operation, cancellationToken);

        // Act
        var changed = await lab.WriteLabelAsync();

        // Assert
        Assert.Equal(lab.Created.Revision + 1, changed.Revision);
        Assert.False(changed.Resource.TryGetProperty("material", out _));
    }

    [Theory]
    [DatabaseLines("add")]
    [DatabaseLines("replace")]
    public async Task PatchAsync_ObjectWithoutTheRightToWriteTheIssuer_MergesTheLabelAndKeepsTheIssuer(
        int databaseLevel,
        int efLevel,
        string operation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ObjectLab.StartAsync(DemoOptions(database), operation, cancellationToken);

        // Act
        await lab.WriteLabelAsync();

        // Assert
        using var state = await lab.ReadEnvelopeAsync();
        var material = state.RootElement.GetProperty("/material");
        Assert.Equal(
            "fixture-new",
            material
                .GetProperty("label")
                .GetString());

        Assert.Equal(
            "fixture-retained",
            material
                .GetProperty("issuer")
                .GetString());
    }

    [Theory]
    [DatabaseLines("add")]
    [DatabaseLines("replace")]
    public async Task PatchAsync_ReplayOfTheObjectWrite_KeepsTheRevision(
        int databaseLevel,
        int efLevel,
        string operation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ObjectLab.StartAsync(DemoOptions(database), operation, cancellationToken);
        var changed = await lab.WriteLabelAsync();

        // Act
        var replay = await lab.WriteLabelAsync();

        // Assert
        Assert.Equal(changed.Revision, replay.Revision);
    }

    [Theory]
    [DatabaseLines("add")]
    [DatabaseLines("replace")]
    public async Task PatchAsync_ObjectWriteThatWouldReplaceTheIssuer_Returns403(
        int databaseLevel,
        int efLevel,
        string operation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ObjectLab.StartAsync(DemoOptions(database), operation, cancellationToken);
        await lab.WriteLabelAsync();

        // Act
        var error = await lab.TryPatchAsync(ObjectLab.IssuerRollback);

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines("add")]
    [DatabaseLines("replace")]
    public async Task PatchAsync_RemovalOfTheWholeObject_Returns403(
        int databaseLevel,
        int efLevel,
        string operation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ObjectLab.StartAsync(DemoOptions(database), operation, cancellationToken);
        await lab.WriteLabelAsync();

        // Act
        var error = await lab.TryPatchAsync("""{"op":"remove","path":"material"}""");

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines("add")]
    [DatabaseLines("replace")]
    public async Task PatchAsync_DeniedObjectWrites_KeepTheEnvelopeTheRevisionAndTheJournal(
        int databaseLevel,
        int efLevel,
        string operation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ObjectLab.StartAsync(DemoOptions(database), operation, cancellationToken);
        var changed = await lab.WriteLabelAsync();
        var envelope = await lab.ReadEnvelopeBytesAsync();

        // Act
        await lab.TryPatchAsync(ObjectLab.IssuerRollback);
        await lab.TryPatchAsync("""{"op":"remove","path":"material"}""");

        // Assert
        Assert.Equal(envelope, await lab.ReadEnvelopeBytesAsync());
        Assert.Equal(changed.Revision, await lab.ReadRevisionAsync());
        Assert.Equal(2, await lab.CountJournalAsync());
    }

    [Theory]
    [DatabaseLines("add")]
    [DatabaseLines("replace")]
    public async Task PatchAsync_RemovalOfTheLabel_KeepsOnlyTheIssuer(
        int databaseLevel,
        int efLevel,
        string operation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ObjectLab.StartAsync(DemoOptions(database), operation, cancellationToken);
        var changed = await lab.WriteLabelAsync();

        // Act
        var removed = await lab.PatchAsync("""{"op":"remove","path":"material.label"}""");

        // Assert
        Assert.Equal(changed.Revision + 1, removed.Revision);
        using var reduced = await lab.ReadEnvelopeAsync();
        var retained = Assert.Single(
            reduced
                .RootElement
                .GetProperty("/material")
                .EnumerateObject());

        Assert.Equal("issuer", retained.Name);
        Assert.Equal("fixture-retained", retained.Value.GetString());
    }

    [Theory]
    [DatabaseLines("add")]
    [DatabaseLines("replace")]
    public async Task PatchAsync_DirectAssignmentOfTheLabel_StoresTheLabel(
        int databaseLevel,
        int efLevel,
        string operation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ObjectLab.StartAsync(DemoOptions(database), operation, cancellationToken);
        await lab.WriteLabelAsync();
        var removed = await lab.PatchAsync("""{"op":"remove","path":"material.label"}""");

        // Act
        var assigned = await lab.PatchAsync("""{"op":"add","path":"material.label","value":"fixture-direct"}""");

        // Assert
        Assert.Equal(removed.Revision + 1, assigned.Revision);
        using var latest = await lab.ReadEnvelopeAsync();
        Assert.Equal(
            "fixture-direct",
            latest
                .RootElement
                .GetProperty("/material")
                .GetProperty("label")
                .GetString());
    }

    private static DbContextOptions DemoOptions(
        ScimTestDatabase database
    ) => database
        .UseHost(new DbContextOptionsBuilder())
        .UseScimStore("Demo_")
        .Options;

    /// <summary>
    /// An asset with a write-only, never-returned material object whose issuer the patching writer may not write;
    /// the object lives encrypted in the private envelope of the asset.
    /// </summary>
    private sealed class ObjectLab : IAsyncDisposable
    {
        internal const string IssuerRollback = """
            {"op":"add","path":"material","value":{"label":"fixture-rollback"}},
            {"op":"replace","path":"material","value":{"issuer":"fixture-retained"}}
            """;

        private readonly CancellationToken _cancellationToken;

        private readonly DbContext _db;
        private readonly string _operation;
        private readonly ScimCustomAttributeProtection _protection = new(new ScimRetainedKeyRing());
        private readonly ScimProvisioningScope _scope;
        private readonly EfScimStore<DbContext> _writer;
        private ScimResourceSnapshot? _created;
        private string _storage = string.Empty;

        private ObjectLab(
            DbContextOptions options,
            string operation,
            CancellationToken cancellationToken
        )
        {
            _db = new DbContext(options);
            _operation = operation;
            _cancellationToken = cancellationToken;
            _scope = new ScimProvisioningScope("tenant", operation, "operator");
            _writer = new EfScimStore<DbContext>(
                _db,
                new ScimUserNamePreparation(),
                TimeProvider.System,
                [],
                customProtection: _protection);
        }

        internal ScimResourceSnapshot Created => _created
            ?? throw new InvalidOperationException("The asset was not created.");

        private string Id => Created
                .Resource
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The asset has no id.");

        public ValueTask DisposeAsync() => _db.DisposeAsync();

        internal static async Task<ObjectLab> StartAsync(
            DbContextOptions options,
            string operation,
            CancellationToken cancellationToken
        )
        {
            var lab = new ObjectLab(options, operation, cancellationToken);
            await lab._db.Database.EnsureCreatedAsync(cancellationToken);
            var input = ScimResourceInputValidator.Parse(
                """{"schemas":["urn:example:asset"],"material":{"label":"fixture-old","issuer":"fixture-retained"}}"""u8
                    .ToArray(),
                ScimCustomAttributeValues.ObjectLab.Type);

            lab._created = await lab._writer.CreateAsync(
                lab._scope,
                ScimCustomAttributeValues.ObjectLab.Type,
                input,
                cancellationToken);

            var id = lab.Id;
            var scope = lab._scope;
            lab._storage = await lab
                ._db
                .Set<ScimResourceRecord>()
                .AsNoTracking()
                .Where(row => row.TenantId == scope.TenantId && row.SourceId == scope.SourceId && row.Id == id)
                .Select(row => row.StorageKey)
                .SingleAsync(cancellationToken);

            return lab;
        }

        /// <summary>Writes a new label to the object with the operation of the case.</summary>
        internal Task<ScimResourceSnapshot> WriteLabelAsync() => PatchAsync(
            $$$"""{"op":"{{{_operation}}}","path":"material","value":{"label":"fixture-new"}}""");

        /// <summary>Patches as the writer that may not write the issuer.</summary>
        internal Task<ScimResourceSnapshot> PatchAsync(
            string operations
        ) => _writer.PatchAsync(
            _scope.WithWritePolicy((_, path) => path != "material.issuer"),
            ScimCustomAttributeValues.ObjectLab.Type,
            Id,
            ScimPatchParser.Parse(
                Encoding.UTF8.GetBytes(
                    """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
                    + operations
                    + "]}"),
                ScimCustomAttributeValues.ObjectLab.Type),
            null,
            _cancellationToken);

        internal async Task<Exception?> TryPatchAsync(
            string operations
        ) => await Record.ExceptionAsync(() => PatchAsync(operations));

        internal Task<byte[]> ReadEnvelopeBytesAsync()
        {
            var storage = _storage;

            return _db
                .Set<ScimPrivateAttributeRecord>()
                .AsNoTracking()
                .Where(row => row.StorageKey == storage)
                .Select(row => row.Envelope)
                .SingleAsync(_cancellationToken);
        }

        /// <summary>Opens the private envelope of the asset.</summary>
        internal async Task<JsonDocument> ReadEnvelopeAsync()
        {
            var binding = new ScimCustomAttributeBinding(
                _scope.TenantId,
                _scope.SourceId,
                Id,
                ScimCustomAttributeValues.ObjectLab.Type.BaseSchema.Id);

            return JsonDocument.Parse(_protection.Unprotect(binding, await ReadEnvelopeBytesAsync()));
        }

        internal async Task<long> ReadRevisionAsync()
        {
            var asset = await _writer.GetAsync(_scope, ScimCustomAttributeValues.ObjectLab.Type, Id, _cancellationToken)
                ?? throw new InvalidOperationException("The asset is missing.");

            return asset.Revision;
        }

        internal Task<int> CountJournalAsync()
        {
            var storage = _storage;

            return _db
                .Set<ScimJournalEntry>()
                .CountAsync(entry => entry.StorageKey == storage, _cancellationToken);
        }
    }
}
