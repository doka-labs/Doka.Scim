using System.Collections.Immutable;
using Doka.Scim.Protocol.Bulk;
using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimGrantedResourceSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task CreateForSubjectAsync_RestrictedReadPolicy_ReturnsOnlyTheReadableFields(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var fields = await FieldAuthorization.StartAsync(Server, databaseLevel, efLevel);

        // Act
        var created = await fields.CreateForSubjectAsync(TestCancellationToken);

        // Assert
        AssertOnlyReadableFields(created);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_RestrictedReadPolicy_ReturnsOnlyTheReadableFields(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var fields = await FieldAuthorization.StartAsync(Server, databaseLevel, efLevel);
        await fields.CreateForSubjectAsync(TestCancellationToken);

        // Act
        var loaded = await fields.Rig.Store.GetAsync(fields.Restricted, UserType, fields.Id, TestCancellationToken);

        // Assert
        Assert.NotNull(loaded);
        AssertOnlyReadableFields(loaded);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_RestrictedReadPolicy_ReturnsAndGuardsOnlyTheReadableFields(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var fields = await FieldAuthorization.StartAsync(Server, databaseLevel, efLevel);
        await fields.CreateForSubjectAsync(TestCancellationToken);

        // Act
        var replaced = await fields.ReplaceAsync(TestCancellationToken);

        // Assert
        AssertOnlyReadableFields(replaced);
        AssertOnlyReadableFields(Assert.Single(fields.Guarded));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_RestrictedReadPolicy_ReturnsAndGuardsOnlyTheReadableFields(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var fields = await FieldAuthorization.StartAsync(Server, databaseLevel, efLevel);
        await fields.CreateForSubjectAsync(TestCancellationToken);
        await fields.ReplaceAsync(TestCancellationToken);
        var guarded = fields.Guarded.Count;

        // Act
        var patched = await fields.PatchAsync(TestCancellationToken);

        // Assert
        AssertOnlyReadableFields(patched);
        AssertOnlyReadableFields(Assert.Single(fields.Guarded.Skip(guarded)));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_SamePatchRepeatedUnderRestriction_ReturnsAndGuardsOnlyTheReadableFields(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var fields = await FieldAuthorization.StartAsync(Server, databaseLevel, efLevel);
        await fields.CreateForSubjectAsync(TestCancellationToken);
        await fields.ReplaceAsync(TestCancellationToken);
        await fields.PatchAsync(TestCancellationToken);
        var guarded = fields.Guarded.Count;

        // Act
        var patched = await fields.PatchAsync(TestCancellationToken);

        // Assert
        AssertOnlyReadableFields(patched);
        AssertOnlyReadableFields(Assert.Single(fields.Guarded.Skip(guarded)));
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_FullScopeAfterRestrictedWrites_KeepsTheUnreadableStoredFields(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var fields = await FieldAuthorization.StartAsync(Server, databaseLevel, efLevel);
        await fields.ArrangeWrittenAsync(TestCancellationToken);

        // Act
        var stored = await fields.Rig.Store.GetAsync(fields.Scope, UserType, fields.Id, TestCancellationToken);

        // Assert
        Assert.NotNull(stored);
        Assert.Equal(
            "Private",
            stored
                .Resource
                .GetProperty("name")
                .GetProperty("familyName")
                .GetString());

        Assert.Equal(
            "Department",
            stored
                .Resource
                .GetProperty(EnterpriseSchema)
                .GetProperty("department")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task FindSubjectResourceIdAsync_IdNotReadable_ReturnsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var fields = await FieldAuthorization.StartAsync(Server, databaseLevel, efLevel);
        await fields.ArrangeWrittenAsync(TestCancellationToken);

        // Act
        var found = await fields.Rig.Store.FindSubjectResourceIdAsync(
            fields.Denied,
            "subject",
            UserType,
            TestCancellationToken);

        // Assert
        Assert.Null(found);
    }

    [Theory]
    [DatabaseLines]
    public async Task FindSubjectResourceIdAsync_IdReadable_ReturnsTheSubjectResource(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var fields = await FieldAuthorization.StartAsync(Server, databaseLevel, efLevel);
        await fields.ArrangeWrittenAsync(TestCancellationToken);

        // Act
        var found = await fields.Rig.Store.FindSubjectResourceIdAsync(
            fields.Scope,
            "subject",
            UserType,
            TestCancellationToken);

        // Assert
        Assert.Equal(fields.Id, found);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_RestrictedReadPolicy_GuardsOnlyTheReadableFields(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var fields = await FieldAuthorization.StartAsync(Server, databaseLevel, efLevel);
        await fields.ArrangeWrittenAsync(TestCancellationToken);
        var guarded = fields.Guarded.Count;

        // Act
        await fields.DeleteAsync(TestCancellationToken);

        // Assert
        AssertOnlyReadableFields(Assert.Single(fields.Guarded.Skip(guarded)));
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_AfterRestrictedWrites_MappingsSawTheCommittedSourceOfEveryWrite(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var fields = await FieldAuthorization.StartAsync(Server, databaseLevel, efLevel);
        await fields.ArrangeWrittenAsync(TestCancellationToken);

        // Act
        await fields.DeleteAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimGrantedResourceValues.CommittedSourceNames, fields.Observer.Names);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateCycleAsync_RestrictedReadPolicy_ReturnsOnlyTheReadableFields(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var fields = await FieldAuthorization.StartAsync(Server, databaseLevel, efLevel);
        await fields.ArrangeDeletedAsync(TestCancellationToken);

        // Act
        var created = await fields.CreateReservedAsync(TestCancellationToken);

        // Assert
        AssertOnlyReadableFields(Assert.Single(created));
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_IdNotReadable_ReturnsNothingForTheBulkCreatedResource(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var fields = await FieldAuthorization.StartAsync(Server, databaseLevel, efLevel);
        await fields.ArrangeDeletedAsync(TestCancellationToken);
        await fields.CreateReservedAsync(TestCancellationToken);

        // Act
        var loaded = await fields.Rig.Store.GetAsync(fields.Denied, UserType, fields.Reserved, TestCancellationToken);

        // Assert
        Assert.Null(loaded);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_IdNotReadable_IsRefusedWith403WithoutStagingOrStoring(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var fields = await FieldAuthorization.StartAsync(Server, databaseLevel, efLevel);
        await fields.ArrangeDeletedAsync(TestCancellationToken);
        await fields.CreateReservedAsync(TestCancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => fields.Rig.Store.CreateAsync(
            fields.Denied,
            UserType,
            FieldAuthorization.Input("invisible"),
            TestCancellationToken));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.DoesNotContain("invisible", fields.Observer.Names);
        Assert.Equal(
            1,
            await fields
                .Rig
                .Db
                .Set<ScimResourceRecord>()
                .CountAsync(TestCancellationToken));
    }

    /// <summary>
    /// Asserts that a result under the restricted read policy holds only the base schema, the given name and a
    /// revision: no user name, family name, version or enterprise extension.
    /// </summary>
    private static void AssertOnlyReadableFields(
        ScimResourceSnapshot snapshot
    )
    {
        var body = snapshot.Resource;
        Assert.False(body.TryGetProperty("userName", out _));
        Assert.False(body.TryGetProperty(EnterpriseSchema, out _));
        Assert.Single(
            body
                .GetProperty("schemas")
                .EnumerateArray());

        Assert.Equal(
            "Visible",
            body
                .GetProperty("name")
                .GetProperty("givenName")
                .GetString());

        Assert.False(
            body
                .GetProperty("name")
                .TryGetProperty("familyName", out _));

        Assert.False(
            body
                .GetProperty("meta")
                .TryGetProperty("version", out _));

        Assert.True(snapshot.Revision > 0);
    }

    /// <summary>
    /// A subject user written under a read policy that hides the user name, the family name, the version and the
    /// enterprise extension; a mapping observes every staged write and the guard records what it was shown.
    /// </summary>
    private sealed class FieldAuthorization : IAsyncDisposable
    {
        private readonly ImmutableArray<ScimPatchOperation> _patch = ScimPatchParser.Parse(
            ("""{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""u8
                + """{"op":"replace","path":"active","value":true}]}"""u8).ToArray(),
            UserType);

        private string? _id;

        private FieldAuthorization(
            GrantedStore rig,
            Observer observer
        )
        {
            Rig = rig;
            Observer = observer;
            Restricted = Scope
                .WithSchemaReadPolicy(schema => schema == UserType.BaseSchema.Id)
                .WithReadPolicy((_, path) => path is not ("userName" or "name.familyName" or "meta.version"));

            Denied = Scope.WithReadPolicy((_, path) => path != "id");
            Reserved = ScimResourceIdAllocator.Default.Allocate(Scope.TenantId, Scope.SourceId, UserType.Name);
        }

        internal GrantedStore Rig { get; }

        internal Observer Observer { get; }

        internal ScimProvisioningScope Scope { get; } = new("tenant", "source", "actor");

        internal ScimProvisioningScope Restricted { get; }

        /// <summary>Gets a scope that may read nothing but the id.</summary>
        internal ScimProvisioningScope Denied { get; }

        internal string Reserved { get; }

        internal List<ScimResourceSnapshot> Guarded { get; } = [];

        internal string Id => _id ?? throw new InvalidOperationException("The subject user was not created.");

        public ValueTask DisposeAsync() => Rig.DisposeAsync();

        internal static async Task<FieldAuthorization> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel
        )
        {
            var observer = new Observer();
            var rig = await GrantedStore.StartAsync(server, databaseLevel, efLevel, TestCancellationToken, observer);

            return new FieldAuthorization(rig, observer);
        }

        internal static ScimResourceInput Input(
            string name
        ) => ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new Dictionary<string, object>
                {
                    ["schemas"] = new[] { UserType.BaseSchema.Id, EnterpriseSchema },
                    ["userName"] = name,
                    ["name"] = new
                    {
                        givenName = "Visible",
                        familyName = "Private",
                    },
                    [EnterpriseSchema] = new { department = "Department" },
                }),
            UserType);

        internal async Task<ScimResourceSnapshot> CreateForSubjectAsync(
            CancellationToken cancellationToken
        )
        {
            var created = await Rig.Store.CreateForSubjectAsync(
                Restricted,
                "subject",
                UserType,
                Input("first"),
                cancellationToken);

            _id = IdOf(created);

            return created;
        }

        internal Task<ScimResourceSnapshot> ReplaceAsync(
            CancellationToken cancellationToken
        ) => Rig.Store.ReplaceAsync(Restricted, UserType, Id, Input("second"), Guard, cancellationToken);

        internal Task<ScimResourceSnapshot> PatchAsync(
            CancellationToken cancellationToken
        ) => Rig.Store.PatchAsync(Restricted, UserType, Id, _patch, Guard, cancellationToken);

        internal Task DeleteAsync(
            CancellationToken cancellationToken
        ) => Rig.Store.DeleteAsync(Restricted, UserType, Id, Guard, cancellationToken);

        internal Task<IReadOnlyList<ScimResourceSnapshot>> CreateReservedAsync(
            CancellationToken cancellationToken
        ) => Rig.Store.CreateCycleAsync(
            [new ScimBulkCreate(Reserved, Restricted, UserType, Input("bulk"))],
            cancellationToken);

        /// <summary>Creates, replaces and twice patches the subject user under the restricted policy.</summary>
        internal async Task ArrangeWrittenAsync(
            CancellationToken cancellationToken
        )
        {
            await CreateForSubjectAsync(cancellationToken);
            await ReplaceAsync(cancellationToken);
            await PatchAsync(cancellationToken);
            await PatchAsync(cancellationToken);
        }

        internal async Task ArrangeDeletedAsync(
            CancellationToken cancellationToken
        )
        {
            await ArrangeWrittenAsync(cancellationToken);
            await DeleteAsync(cancellationToken);
        }

        private void Guard(
            ScimResourceSnapshot snapshot
        ) => Guarded.Add(snapshot);
    }
}
