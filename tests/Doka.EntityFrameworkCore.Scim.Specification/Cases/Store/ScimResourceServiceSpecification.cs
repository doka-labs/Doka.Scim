namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimResourceServiceSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const string ClientOwnedBadge = """
        {"schemas":["urn:example:Badge"],"label":"one","id":"client-id","externalId":"Customer:7",
         "meta":{"created":"1999-01-01T00:00:00Z","lastModified":"1999-01-01T00:00:00Z","resourceType":"User"}}
        """;

    private const string CoreFirst = """["urn:example:Badge","urn:example:labels"]""";
    private const string ExtensionFirst = """["urn:example:labels","urn:example:Badge"]""";

    protected ScimResourceServiceSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_ClientIdAndMeta_AssignsAServerIdAndTheStoreClock(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var start = lab.Clock.Now;

        // Act
        var created = await lab.ClockStore.CreateAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.Shared.Type,
            Input(ClientOwnedBadge),
            TestCancellationToken);

        // Assert
        var id = created
            .Resource
            .GetProperty("id")
            .GetString();

        Assert.False(string.IsNullOrEmpty(id));
        Assert.NotEqual("client-id", id);
        var meta = created.Resource.GetProperty("meta");
        Assert.Equal(
            "Badge",
            meta
                .GetProperty("resourceType")
                .GetString());

        Assert.Equal(
            start,
            meta
                .GetProperty("created")
                .GetDateTimeOffset());

        Assert.Equal(
            start,
            meta
                .GetProperty("lastModified")
                .GetDateTimeOffset());
    }

    [Theory]
    [DatabaseLines("source")]
    [DatabaseLines("second-source")]
    public async Task CreateAsync_SameClientInputAgain_CreatesAnotherResourceWithTheExternalId(
        int databaseLevel,
        int efLevel,
        string source
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var first = await lab.ClockStore.CreateAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.Shared.Type,
            Input(ClientOwnedBadge),
            TestCancellationToken);

        var scope = new ScimProvisioningScope("tenant", source, "actor");

        // Act
        var duplicate = await lab.ClockStore.CreateAsync(
            scope,
            ScimResourceServiceValues.Shared.Type,
            Input(ClientOwnedBadge),
            TestCancellationToken);

        // Assert
        Assert.NotEqual(
            Id(first),
            duplicate
                .Resource
                .GetProperty("id")
                .GetString());

        Assert.Equal(
            "Customer:7",
            duplicate
                .Resource
                .GetProperty("externalId")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_ResourceOfAnotherSource_ReturnsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var created = await lab.ClockStore.CreateAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.Shared.Type,
            Input(ClientOwnedBadge),
            TestCancellationToken);

        var other = new ScimProvisioningScope("tenant", "second-source", "actor");

        // Act
        var found = await lab.ClockStore.GetAsync(
            other,
            ScimResourceServiceValues.Shared.Type,
            Id(created),
            TestCancellationToken);

        // Assert
        Assert.Null(found);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_ClientIdAndMeta_KeepsTheServerIdAndCreationTimeAndDropsTheExternalId(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var start = lab.Clock.Now;
        var created = await lab.ClockStore.CreateAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.Shared.Type,
            Input(ClientOwnedBadge),
            TestCancellationToken);

        var id = Id(created);
        lab.Clock.Now = start.AddHours(2);

        // Act
        var replaced = await lab.ClockStore.ReplaceAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.Shared.Type,
            id,
            Input("""{"schemas":["urn:example:Badge"],"label":"two","id":"other","meta":{"resourceType":"Group"}}"""),
            null,
            TestCancellationToken);

        // Assert
        Assert.Equal(
            id,
            replaced
                .Resource
                .GetProperty("id")
                .GetString());

        Assert.False(replaced.Resource.TryGetProperty("externalId", out _));
        var meta = replaced.Resource.GetProperty("meta");
        Assert.Equal(
            "Badge",
            meta
                .GetProperty("resourceType")
                .GetString());

        Assert.Equal(
            start,
            meta
                .GetProperty("created")
                .GetDateTimeOffset());

        Assert.Equal(
            lab.Clock.Now,
            meta
                .GetProperty("lastModified")
                .GetDateTimeOffset());
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_ExtensionIdWithheld_ReturnsTheResourceIdWithoutTheExtension(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var id = await CreateStaffBadgeAsync(lab);

        // Act
        var visible = await lab.Store.GetAsync(
            WithoutStaffId(),
            ScimResourceServiceValues.StaffBadge,
            id,
            TestCancellationToken);

        // Assert
        Assert.NotNull(visible);
        Assert.Equal(
            id,
            visible
                .Resource
                .GetProperty("id")
                .GetString());

        Assert.False(visible.Resource.TryGetProperty(ScimResourceServiceValues.StaffSchema, out _));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_OmittingAHiddenExtensionId_KeepsTheStoredId(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var id = await CreateStaffBadgeAsync(lab);

        // Act
        await lab.Store.ReplaceAsync(
            WithoutStaffId(),
            ScimResourceServiceValues.StaffBadge,
            id,
            StaffBadge("""{"schemas":["urn:example:Badge"],"label":"two"}"""),
            null,
            TestCancellationToken);

        // Assert
        var preserved = await lab.Store.GetAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.StaffBadge,
            id,
            TestCancellationToken);

        Assert.NotNull(preserved);
        Assert.Equal(
            "two",
            preserved
                .Resource
                .GetProperty("label")
                .GetString());

        Assert.Equal(
            "import-key",
            preserved
                .Resource
                .GetProperty(ScimResourceServiceValues.StaffSchema)
                .GetProperty("id")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_ExtensionOmittedWithFullRights_ClearsItAndKeepsTheResourceId(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var id = await CreateStaffBadgeAsync(lab);

        // Act
        await lab.Store.ReplaceAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.StaffBadge,
            id,
            StaffBadge("""{"schemas":["urn:example:Badge"],"label":"two"}"""),
            null,
            TestCancellationToken);

        // Assert
        var cleared = await lab.Store.GetAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.StaffBadge,
            id,
            TestCancellationToken);

        Assert.NotNull(cleared);
        Assert.False(cleared.Resource.TryGetProperty(ScimResourceServiceValues.StaffSchema, out _));
        Assert.Equal(
            id,
            cleared
                .Resource
                .GetProperty("id")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_SchemasReordered_KeepsTheRevision(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var created = await lab.Store.CreateAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.LabeledBadge,
            LabeledBadge(CoreFirst, """["base"]"""),
            TestCancellationToken);

        // Act
        var reordered = await lab.Store.ReplaceAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.LabeledBadge,
            Id(created),
            LabeledBadge(ExtensionFirst, """["base"]"""),
            null,
            TestCancellationToken);

        // Assert
        Assert.Equal(created.Revision, reordered.Revision);
    }

    [Theory]
    [DatabaseLines("null")]
    [DatabaseLines("[]")]
    public async Task ReplaceAsync_CoreListUnassigned_ClearsOnlyTheCoreListAtTheNextRevision(
        int databaseLevel,
        int efLevel,
        string cleared
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var created = await lab.Store.CreateAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.LabeledBadge,
            LabeledBadge(CoreFirst, """["base"]"""),
            TestCancellationToken);

        var id = Id(created);
        var reordered = await lab.Store.ReplaceAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.LabeledBadge,
            id,
            LabeledBadge(ExtensionFirst, """["base"]"""),
            null,
            TestCancellationToken);

        RequireOutcome(created.Revision, reordered.Revision);

        // Act
        var removed = await lab.Store.ReplaceAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.LabeledBadge,
            id,
            LabeledBadge(ExtensionFirst, cleared),
            null,
            TestCancellationToken);

        // Assert
        Assert.Equal(created.Revision + 1, removed.Revision);
        await using var reader = lab.NewContext();
        var loaded = await CreateStore(reader)
            .GetAsync(
                ScimResourceServiceValues.Shared.Scope,
                ScimResourceServiceValues.LabeledBadge,
                id,
                TestCancellationToken);

        Assert.NotNull(loaded);
        var resource = loaded.Resource;
        Assert.Equal(
            "Badge",
            resource
                .GetProperty("meta")
                .GetProperty("resourceType")
                .GetString());

        Assert.Equal(
            id,
            resource
                .GetProperty("id")
                .GetString());

        Assert.False(resource.TryGetProperty("notes", out _));
        Assert.Equal(
            "private",
            Assert
                .Single(
                    resource
                        .GetProperty(ScimResourceServiceValues.Labels.Id)
                        .GetProperty("notes")
                        .EnumerateArray())
                .GetString());

        Assert.Equal(
            new[] { ScimResourceServiceValues.LabeledBadge.BaseSchema.Id, ScimResourceServiceValues.Labels.Id }.Order(
                StringComparer.Ordinal),
            resource
                .GetProperty("schemas")
                .EnumerateArray()
                .Select(value => value.GetString())
                .Order(StringComparer.Ordinal));

        Assert.Equal(
            2,
            await reader
                .Set<ScimJournalEntry>()
                .CountAsync(TestCancellationToken));
    }

    private static ScimProvisioningScope WithoutStaffId()
    {
        static bool Grant(
            string namespaceId,
            string path
        ) => namespaceId != ScimResourceServiceValues.StaffSchema || path != "id";

        return ScimResourceServiceValues
            .Shared
            .Scope
            .WithReadPolicy(Grant)
            .WithWritePolicy(Grant);
    }

    private static ScimResourceInput StaffBadge(
        string json
    ) => ScimResourceInputValidator.Parse(Encoding.UTF8.GetBytes(json), ScimResourceServiceValues.StaffBadge);

    private static async Task<string> CreateStaffBadgeAsync(
        ServiceLab lab
    )
    {
        var created = await lab.Store.CreateAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.StaffBadge,
            StaffBadge(
                """
                {"schemas":["urn:example:Badge","urn:example:staff"],"label":"one",
                 "urn:example:staff":{"id":"import-key"}}
                """),
            TestCancellationToken);

        return Id(created);
    }

    private static ScimResourceInput LabeledBadge(
        string schemas,
        string notes
    ) => ScimResourceInputValidator.Parse(
        Encoding.UTF8.GetBytes(
            $$$"""
            {"schemas":{{{schemas}}},"label":"entry","notes":{{{notes}}},
             "urn:example:labels":{"notes":["private"]}}
            """),
        ScimResourceServiceValues.LabeledBadge);
}
