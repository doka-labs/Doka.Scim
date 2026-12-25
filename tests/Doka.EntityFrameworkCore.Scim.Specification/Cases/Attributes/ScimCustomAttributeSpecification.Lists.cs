using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Doka.AspNetCore.Scim.Credentials;
using Doka.EntityFrameworkCore.Scim.Specification.Infrastructure;
using Doka.Scim.Protocol.Credentials;
using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimCustomAttributeSpecification<TServer>
{
    private const string InitialBadges =
        """[{"value":"a","type":"work","label":"A","costCode":"10","token":"fixture-a"},"""
        + """{"value":"b","type":"work","label":"B","costCode":"20","token":"fixture-b"}]""";

    private const string RevisedBadges = """[{"value":"b","type":"work","label":"revised B","costCode":"20"},"""
        + """{"value":"a","type":"work","label":"revised A","costCode":"10"}]""";

    private const string AssignSerials = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"add","path":"serials",
        "value":["A","B"]}]}
        """;

    [Theory]
    [DatabaseLines("urn:example:badges")]
    [DatabaseLines("https://schemas.example/office~1/badges")]
    public async Task ReplaceAsync_ReassigningPrivateCostCodesWithoutTheirWriteAccess_IsForbidden(
        int databaseLevel,
        int efLevel,
        string schemaId
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var subject = await ArrangeBadgeListAsync(databaseLevel, efLevel, schemaId, cancellationToken);
        var swapped = subject.Input(
            """[{"value":"b","type":"work","label":"B","costCode":"10"},"""
            + """{"value":"a","type":"work","label":"A","costCode":"20"}]""");

        // Act
        var error = await Record.ExceptionAsync(() => subject.ReplaceAsync(
            subject.Scope.WithWritePolicy((_, field) => field != "badges.costCode"),
            swapped,
            cancellationToken));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines("urn:example:badges", "/urn:example:badges")]
    [DatabaseLines("https://schemas.example/office~1/badges", "/https:~1~1schemas.example~1office~01~1badges")]
    public async Task ReplaceAsync_VisibleFieldsRevised_RetainsPrivateValuesWithTheirAuthorizedOwners(
        int databaseLevel,
        int efLevel,
        string schemaId,
        string schemaLocation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var subject = await ArrangeBadgeListAsync(databaseLevel, efLevel, schemaId, cancellationToken);

        // Act
        var result = await subject.ReplaceAsync(subject.Limited, subject.Input(RevisedBadges), cancellationToken);

        // Assert
        var badges = result
            .Resource
            .GetProperty(schemaId)
            .GetProperty("badges");

        Assert.Equal(
            ["revised B", "revised A"],
            badges
                .EnumerateArray()
                .Select(entry => entry
                    .GetProperty("label")
                    .GetString()));

        Assert.All(badges.EnumerateArray(), entry => Assert.False(entry.TryGetProperty("token", out _)));
        await AssertRetainedBadgesAsync(subject, schemaLocation, cancellationToken);
    }

    [Theory]
    [DatabaseLines("urn:example:badges")]
    [DatabaseLines("https://schemas.example/office~1/badges")]
    public async Task ReplaceAsync_DroppingEntryWithPrivateValuesWithoutTheirWriteAccess_IsForbidden(
        int databaseLevel,
        int efLevel,
        string schemaId
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var subject = await ArrangeBadgeListAsync(databaseLevel, efLevel, schemaId, cancellationToken);
        await subject.ReplaceAsync(subject.Limited, subject.Input(RevisedBadges), cancellationToken);
        var remaining = subject.Input("""[{"value":"a","type":"work","label":"remaining","costCode":"10"}]""");

        // Act
        var error = await Record.ExceptionAsync(() => subject.ReplaceAsync(
            subject.Limited,
            remaining,
            cancellationToken));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines("urn:example:badges")]
    [DatabaseLines("https://schemas.example/office~1/badges")]
    public async Task GetAsync_ReadPolicyWithoutCostCode_ReturnsRevisedEntriesWithoutCostCodes(
        int databaseLevel,
        int efLevel,
        string schemaId
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var subject = await ArrangeBadgeListAsync(databaseLevel, efLevel, schemaId, cancellationToken);
        await subject.ReplaceAsync(subject.Limited, subject.Input(RevisedBadges), cancellationToken);
        await using var verification = subject.Store.Services.CreateAsyncScope();
        var reader = verification.ServiceProvider.GetRequiredService<IScimResourceService>();

        // Act
        var restricted = await reader.GetAsync(
            subject.Scope.WithReadPolicy((_, field) => field != "badges.costCode"),
            subject.Type,
            subject.Id,
            cancellationToken);

        // Assert
        Assert.NotNull(restricted);
        var visible = restricted
            .Resource
            .GetProperty(schemaId)
            .GetProperty("badges")
            .EnumerateArray()
            .ToArray();

        Assert.Equal(
            ["b", "a"],
            visible.Select(item => item
                .GetProperty("value")
                .GetString()));

        Assert.All(visible, item => Assert.False(item.TryGetProperty("costCode", out _)));
    }

    [Theory]
    [DatabaseLines("urn:example:badges")]
    [DatabaseLines("https://schemas.example/office~1/badges")]
    public async Task PatchAsync_RemovingEntryWithPrivateTokenWithoutItsWriteAccess_IsForbidden(
        int databaseLevel,
        int efLevel,
        string schemaId
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var subject = await ArrangeBadgeListAsync(databaseLevel, efLevel, schemaId, cancellationToken);
        await subject.ReplaceAsync(subject.Limited, subject.Input(RevisedBadges), cancellationToken);
        await using var request = subject.Store.Services.CreateAsyncScope();
        var service = request.ServiceProvider.GetRequiredService<IScimResourceService>();

        // Act
        var error = await Record.ExceptionAsync(() => service.PatchAsync(
            subject.Limited,
            subject.Type,
            subject.Id,
            subject.RemoveEntryB(),
            null,
            cancellationToken));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines("urn:example:badges", "/urn:example:badges")]
    [DatabaseLines("https://schemas.example/office~1/badges", "/https:~1~1schemas.example~1office~01~1badges")]
    public async Task PatchAsync_RemovingEntryWithFullWriteAccess_MovesTheRemainingTokenToItsNewPosition(
        int databaseLevel,
        int efLevel,
        string schemaId,
        string schemaLocation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var subject = await ArrangeBadgeListAsync(databaseLevel, efLevel, schemaId, cancellationToken);
        await subject.ReplaceAsync(subject.Limited, subject.Input(RevisedBadges), cancellationToken);
        await using var request = subject.Store.Services.CreateAsyncScope();
        var service = request.ServiceProvider.GetRequiredService<IScimResourceService>();

        // Act
        var patched = await service.PatchAsync(
            subject.Scope,
            subject.Type,
            subject.Id,
            subject.RemoveEntryB(),
            null,
            cancellationToken);

        // Assert
        var remaining = Assert.Single(
            patched
                .Resource
                .GetProperty(schemaId)
                .GetProperty("badges")
                .EnumerateArray());

        Assert.Equal(
            "a",
            remaining
                .GetProperty("value")
                .GetString());

        Assert.False(remaining.TryGetProperty("token", out _));
        var db = request.ServiceProvider.GetRequiredService<Host>();
        var updated = await db
            .Set<ScimPrivateAttributeRecord>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var last = Assert.Single(subject.UnprotectTokens(updated));
        Assert.Equal(schemaLocation + "/badges/0/token", last.Key);
        Assert.Equal("fixture-a", last.Value.GetString());
        Assert.Equal(
            3,
            await db
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_FirstAssignmentOfEmptyImmutableList_AdvancesTheRevision(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var store = await CreateStoreAsync(databaseLevel, efLevel, _ => { }, cancellationToken);
        var created = await CreateAssetAsync(store, cancellationToken);
        var id = Assert.IsType<string>(
            created
                .Resource
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        // Act
        var assigned = await PatchAssetAsync(store, id, AssignSerials, cancellationToken);

        // Assert
        Assert.Equal(created.Revision + 1, assigned.Revision);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_AddingExistingValueToImmutableList_KeepsTheRevision(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var store = await CreateStoreAsync(databaseLevel, efLevel, _ => { }, cancellationToken);
        var (id, revision) = await ArrangeAssignedAssetAsync(store, cancellationToken);

        // Act
        var unchanged = await PatchAssetAsync(
            store,
            id,
            """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"add","path":"serials",
            "value":["B"]}]}
            """,
            cancellationToken);

        // Assert
        Assert.Equal(revision, unchanged.Revision);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_RemovingAssignedImmutableListInAtomicPatch_IsRejectedWithoutChangingResourceOrJournal(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var store = await CreateStoreAsync(databaseLevel, efLevel, _ => { }, cancellationToken);
        var (id, revision) = await ArrangeAssignedAssetAsync(store, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => PatchAssetAsync(
            store,
            id,
            """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
                {"op":"replace","path":"label","value":"uncommitted"},{"op":"remove","path":"serials"}]}
            """,
            cancellationToken));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, "mutability"), (rejection.Status, rejection.ScimType));
        await using var observed = store.Services.CreateAsyncScope();
        var actual = await observed
            .ServiceProvider
            .GetRequiredService<IScimResourceService>()
            .GetAsync(
                ScimCustomAttributeValues.AssetScope,
                ScimCustomAttributeValues.ImmutableAsset,
                id,
                cancellationToken);

        Assert.NotNull(actual);
        Assert.Equal(revision, actual.Revision);
        Assert.Equal(
            "initial",
            actual
                .Resource
                .GetProperty("label")
                .GetString());

        Assert.Equal(
            ["A", "B"],
            actual
                .Resource
                .GetProperty("serials")
                .EnumerateArray()
                .Select(item => item.GetString()));

        Assert.Equal(
            2,
            await observed
                .ServiceProvider
                .GetRequiredService<Host>()
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));
    }

    private static async Task<ScimResourceSnapshot> CreateAssetAsync(
        StoreHost store,
        CancellationToken cancellationToken
    )
    {
        await using var creation = store.Services.CreateAsyncScope();
        var input = ScimResourceInputValidator.Parse(
            """{"schemas":["urn:example:Asset"],"label":"initial","serials":[]}"""u8.ToArray(),
            ScimCustomAttributeValues.ImmutableAsset);

        return await creation
            .ServiceProvider
            .GetRequiredService<IScimResourceService>()
            .CreateAsync(
                ScimCustomAttributeValues.AssetScope,
                ScimCustomAttributeValues.ImmutableAsset,
                input,
                cancellationToken);
    }

    private static async Task<(string Id, long Revision)> ArrangeAssignedAssetAsync(
        StoreHost store,
        CancellationToken cancellationToken
    )
    {
        var created = await CreateAssetAsync(store, cancellationToken);
        var id = Assert.IsType<string>(
            created
                .Resource
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        var assigned = await PatchAssetAsync(store, id, AssignSerials, cancellationToken);

        return (id, assigned.Revision);
    }

    private static async Task<ScimResourceSnapshot> PatchAssetAsync(
        StoreHost store,
        string id,
        string patch,
        CancellationToken cancellationToken
    )
    {
        await using var request = store.Services.CreateAsyncScope();

        return await request
            .ServiceProvider
            .GetRequiredService<IScimResourceService>()
            .PatchAsync(
                ScimCustomAttributeValues.AssetScope,
                ScimCustomAttributeValues.ImmutableAsset,
                id,
                ScimPatchParser.Parse(Encoding.UTF8.GetBytes(patch), ScimCustomAttributeValues.ImmutableAsset),
                null,
                cancellationToken);
    }

    private static async Task AssertRetainedBadgesAsync(
        BadgeListSubject subject,
        string schemaLocation,
        CancellationToken cancellationToken
    )
    {
        await using var verification = subject.Store.Services.CreateAsyncScope();
        var db = verification.ServiceProvider.GetRequiredService<Host>();
        var stored = await verification
            .ServiceProvider
            .GetRequiredService<IScimResourceService>()
            .GetAsync(subject.Scope, subject.Type, subject.Id, cancellationToken);

        Assert.NotNull(stored);
        var retained = stored
            .Resource
            .GetProperty(subject.Schema.Id)
            .GetProperty("badges")
            .EnumerateArray()
            .ToArray();

        Assert.Equal(
            [("b", "20"), ("a", "10")],
            retained.Select(badge => (badge
                .GetProperty("value")
                .GetString(), badge
                .GetProperty("costCode")
                .GetString())));

        Assert.All(retained, entry => Assert.False(entry.TryGetProperty("token", out _)));
        Assert.False(
            await db
                .Set<ScimAttributeRecord>()
                .AnyAsync(row => row.AttributePath == "badges.token", cancellationToken));

        var record = await db
            .Set<ScimPrivateAttributeRecord>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var contents = subject.UnprotectTokens(record);
        Assert.Equal(2, contents.Count);
        Assert.Equal(
            "fixture-b",
            contents[schemaLocation + "/badges/0/token"]
                .GetString());

        Assert.Equal(
            "fixture-a",
            contents[schemaLocation + "/badges/1/token"]
                .GetString());

        Assert.Equal(
            2,
            await db
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));
    }

    private async Task<BadgeListSubject> ArrangeBadgeListAsync(
        int databaseLevel,
        int efLevel,
        string schemaId,
        CancellationToken cancellationToken
    )
    {
        var protection = new ScimCustomAttributeProtection(new ScimRetainedKeyRing());
        var store = await CreateStoreAsync(
            databaseLevel,
            efLevel,
            services => services.AddSingleton<IScimCustomAttributeProtection>(protection),
            cancellationToken);

        try
        {
            var subject = new BadgeListSubject(store, protection, schemaId);
            await using var creation = store.Services.CreateAsyncScope();
            var created = await creation
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .CreateAsync(subject.Scope, subject.Type, subject.Input(InitialBadges), cancellationToken);

            subject.Id = Assert.IsType<string>(
                created
                    .Resource
                    .GetProperty("id")
                    .GetString(),
                exactMatch: false);

            return subject;
        }
        catch
        {
            await store.DisposeAsync();

            throw;
        }
    }

    /// <summary>A user whose private badge list keeps cost codes and write-only tokens per entry.</summary>
    private protected sealed class BadgeListSubject : IAsyncDisposable
    {
        private readonly ScimCustomAttributeProtection _protection;

        public BadgeListSubject(
            StoreHost store,
            ScimCustomAttributeProtection protection,
            string schemaId
        )
        {
            Store = store;
            _protection = protection;
            Schema = new ScimSchemaDefinition(
                schemaId,
                "Badges",
                [
                    new ScimAttributeDefinition(
                        "badges",
                        ScimAttributeType.Complex,
                        multiValued: true,
                        subAttributes:
                        [
                            new ScimAttributeDefinition("value", ScimAttributeType.Text),
                            new ScimAttributeDefinition("type", ScimAttributeType.Text),
                            new ScimAttributeDefinition("label", ScimAttributeType.Text),
                            new ScimAttributeDefinition("costCode", ScimAttributeType.Text),
                            new ScimAttributeDefinition(
                                "token",
                                ScimAttributeType.Text,
                                mutability: ScimMutability.WriteOnly,
                                returned: ScimReturned.Never),
                        ]),
                ]);

            Type = new ScimResourceTypeDefinition(
                "User",
                "/Users",
                ScimIdentityResourceTypes.User.BaseSchema,
                [new ScimSchemaExtension(Schema, false)]);
        }

        public StoreHost Store { get; }

        public ScimSchemaDefinition Schema { get; }

        public ScimResourceTypeDefinition Type { get; }

        public ScimProvisioningScope Scope { get; } = new("tenant", "directory", "client");

        public ScimProvisioningScope Limited
            => Scope.WithWritePolicy((_, attribute) => attribute is not ("badges.token" or "badges.costCode"));

        public string Id { get; set; } = "";

        public ValueTask DisposeAsync() => Store.DisposeAsync();

        public ScimResourceInput Input(
            string badges
        ) => ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new JsonObject
                {
                    ["schemas"] = new JsonArray(Type.BaseSchema.Id, Schema.Id),
                    ["userName"] = "subject",
                    [Schema.Id] = new JsonObject { ["badges"] = JsonNode.Parse(badges) },
                }),
            Type);

        public ImmutableArray<ScimPatchOperation> RemoveEntryB() => ScimPatchParser.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { ScimMessageUris.PatchOp },
                    Operations = new[]
                    {
                        new
                        {
                            op = "remove",
                            path = Schema.Id + ":badges[value eq \"b\"]",
                        },
                    },
                }),
            Type);

        public Dictionary<string, JsonElement> UnprotectTokens(
            ScimPrivateAttributeRecord record
        ) => Assert.IsType<Dictionary<string, JsonElement>>(
            JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
                _protection.Unprotect(
                    new ScimCustomAttributeBinding(Scope.TenantId, Scope.SourceId, Id, Type.BaseSchema.Id),
                    record.Envelope)),
            exactMatch: false);

        public async Task<ScimResourceSnapshot> ReplaceAsync(
            ScimProvisioningScope grant,
            ScimResourceInput input,
            CancellationToken cancellationToken
        )
        {
            await using var update = Store.Services.CreateAsyncScope();

            return await update
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .ReplaceAsync(grant, Type, Id, input, null, cancellationToken);
        }
    }
}
