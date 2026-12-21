namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimJournalSpecification<TServer>
{
    [Theory]
    [DatabaseLines(false, false)]
    [DatabaseLines(false, true)]
    [DatabaseLines(true, false)]
    [DatabaseLines(true, true)]
    public async Task ReadAsync_FirstPageOfADeletedUser_ReturnsTheFirstRevisionAndMore(
        int databaseLevel,
        int efLevel,
        bool allowValues,
        bool allowMappings
    )
    {
        // Arrange
        await using var rig = await JournalRig.StartAsync(Server, databaseLevel, efLevel, observed: true);
        var (journal, id) = await ArrangeDeletedUserAsync(rig, new PayloadPolicy(allowValues, allowMappings));

        // Act
        var history = await journal.ReadAsync(
            ScimJournalValues.AuditScope,
            "User",
            id,
            0,
            1,
            null,
            null,
            TestCancellationToken);

        // Assert
        Assert.True(history.HasMore);
        Assert.Equal(
            1,
            Assert.Single(history.Entries)
                .Revision);
    }

    [Theory]
    [DatabaseLines(false, false, 0, 0)]
    [DatabaseLines(false, true, 0, 1)]
    [DatabaseLines(true, false, 1, 0)]
    [DatabaseLines(true, true, 1, 1)]
    public async Task ReadAsync_PayloadPolicy_ReadsOnlyTheAuthorizedPayloadColumnsAfterTheMetadata(
        int databaseLevel,
        int efLevel,
        bool allowValues,
        bool allowMappings,
        int valueReads,
        int mappingReads
    )
    {
        // Arrange
        await using var rig = await JournalRig.StartAsync(Server, databaseLevel, efLevel, observed: true);
        var (journal, id) = await ArrangeDeletedUserAsync(rig, new PayloadPolicy(allowValues, allowMappings));
        rig.Observer.Reads.Clear();

        // Act
        await journal.ReadAsync(
            ScimJournalValues.AuditScope,
            "User",
            id,
            0,
            1,
            null,
            null,
            TestCancellationToken);

        // Assert
        var reads = rig.Observer.Reads;
        Assert.DoesNotContain("ReleasedValues", reads[0], StringComparison.Ordinal);
        Assert.DoesNotContain("MappingLinks", reads[0], StringComparison.Ordinal);
        Assert.Equal(valueReads, reads.Count(sql => sql.Contains("ReleasedValues", StringComparison.Ordinal)));
        Assert.Equal(mappingReads, reads.Count(sql => sql.Contains("MappingLinks", StringComparison.Ordinal)));
        Assert.Equal(1 + valueReads + mappingReads, reads.Count);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_ExtensionFieldsWithCommonNames_JournalsQualifiedPaths(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await JournalRig.StartAsync(Server, databaseLevel, efLevel);
        var policy = new ExtensionAuditPolicy(ScimJournalValues.StaffSchema);
        var store = rig.Store(policy);
        var id = IdOf(
            await store.CreateAsync(
                ScimJournalValues.AuditScope,
                ScimJournalValues.StaffType,
                StaffInput("first"),
                TestCancellationToken));

        // Act
        await store.ReplaceAsync(
            ScimJournalValues.AuditScope,
            ScimJournalValues.StaffType,
            id,
            StaffInput("second"),
            null,
            TestCancellationToken);

        // Assert
        var history = await rig
            .Journal(store, policy)
            .ReadAsync(
                ScimJournalValues.AuditScope,
                ScimJournalValues.StaffType.Name,
                id,
                0,
                10,
                null,
                null,
                TestCancellationToken);

        Assert.Equal(
            [
                ScimJournalValues.StaffSchema + ":id", ScimJournalValues.StaffSchema + ":meta",
                ScimJournalValues.StaffSchema + ":schemas",
            ],
            Assert
                .Single(history.Entries.Skip(1))
                .ChangedPaths
                .Order(StringComparer.Ordinal));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_CapturedExtensionField_JournalsItsQualifiedValueBeforeAndAfter(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await JournalRig.StartAsync(Server, databaseLevel, efLevel);
        var policy = new ExtensionAuditPolicy(ScimJournalValues.StaffSchema);
        var store = rig.Store(policy);
        var id = IdOf(
            await store.CreateAsync(
                ScimJournalValues.AuditScope,
                ScimJournalValues.StaffType,
                StaffInput("first"),
                TestCancellationToken));

        // Act
        await store.ReplaceAsync(
            ScimJournalValues.AuditScope,
            ScimJournalValues.StaffType,
            id,
            StaffInput("second"),
            null,
            TestCancellationToken);

        // Assert
        var history = await rig
            .Journal(store, policy)
            .ReadAsync(
                ScimJournalValues.AuditScope,
                ScimJournalValues.StaffType.Name,
                id,
                0,
                10,
                null,
                null,
                TestCancellationToken);

        var captured = Assert.Single(
            Assert.Single(history.Entries.Skip(1))
                .Values);

        Assert.Equal(ScimJournalValues.StaffSchema + ":id", captured.Key);
        Assert.Equal(
            "first",
            Assert
                .NotNull(captured.Value.Before)
                .GetString());

        Assert.Equal(
            "second",
            Assert
                .NotNull(captured.Value.After)
                .GetString());
    }

    private static ScimResourceInput StaffInput(
        string value
    ) => ScimResourceInputValidator.Parse(
        JsonSerializer.SerializeToUtf8Bytes(
            new Dictionary<string, object>
            {
                ["schemas"] = new[] { ScimJournalValues.StaffType.BaseSchema.Id, ScimJournalValues.StaffSchema },
                ["userName"] = "staff",
                [ScimJournalValues.StaffSchema] = new
                {
                    id = value,
                    meta = value,
                    schemas = value,
                },
            }),
        ScimJournalValues.StaffType);

    /// <summary>
    /// Creates and deletes a user and returns a journal under the given policy and the id of the user.
    /// </summary>
    private static async Task<(EfScimJournal<DbContext> Journal, string Id)> ArrangeDeletedUserAsync(
        JournalRig rig,
        ScimJournalPolicy policy
    )
    {
        var store = rig.Store();
        var user = await store.CreateUserAsync(
            ScimJournalValues.AuditScope,
            new ScimUserCreate("audit-subject"),
            TestCancellationToken);

        await store.DeleteAsync(ScimJournalValues.AuditScope, UserType, user.Id, null, TestCancellationToken);

        return (rig.Journal(store, policy), user.Id);
    }

    private static string IdOf(
        ScimResourceSnapshot snapshot
    ) => snapshot
            .Resource
            .GetProperty("id")
            .GetString()
        ?? throw new InvalidOperationException("The resource has no id.");
}
