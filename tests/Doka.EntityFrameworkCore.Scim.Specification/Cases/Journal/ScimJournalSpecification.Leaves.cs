namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimJournalSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task ReadAsync_OrdinaryReaderOfTheInventory_Returns403(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await JournalRig.StartAsync(Server, databaseLevel, efLevel, observed: true);
        var subject = await NamedSubject.ArrangeDeletedAsync(rig);

        // Act
        var error = await Record.ExceptionAsync(() => subject.Journal.ReadAsync(
            new ScimProvisioningScope("tenant", "feed", "ordinary-scim-reader"),
            "User",
            subject.Id,
            0,
            1,
            null,
            null,
            TestCancellationToken));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadAsync_AuditorOfAnotherInventory_ReturnsNoEntry(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await JournalRig.StartAsync(Server, databaseLevel, efLevel, observed: true);
        var subject = await NamedSubject.ArrangeDeletedAsync(rig);

        // Act
        var history = await subject.Journal.ReadAsync(
            new ScimProvisioningScope("tenant", "other", "auditor"),
            "User",
            subject.Id,
            0,
            1,
            null,
            null,
            TestCancellationToken);

        // Assert
        Assert.Empty(history.Entries);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadAsync_FirstPage_QueriesTheMetadataThenOnlyTheValuesWithoutWriteConfirmations(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await JournalRig.StartAsync(Server, databaseLevel, efLevel, observed: true);
        var subject = await NamedSubject.ArrangeDeletedAsync(rig);
        rig.Observer.Reads.Clear();

        // Act
        await subject.Journal.ReadAsync(
            ScimJournalValues.AuditScope,
            "User",
            subject.Id,
            0,
            1,
            null,
            null,
            TestCancellationToken);

        // Assert
        Assert.Collection(
            rig.Observer.Reads,
            metadata =>
            {
                Assert.DoesNotContain("ReleasedValues", metadata, StringComparison.Ordinal);
                Assert.DoesNotContain("MappingLinks", metadata, StringComparison.Ordinal);
            },
            payload =>
            {
                Assert.Contains("ReleasedValues", payload, StringComparison.Ordinal);
                Assert.DoesNotContain("MappingLinks", payload, StringComparison.Ordinal);
            });

        Assert.All(
            rig.Observer.Reads,
            query => Assert.DoesNotContain("WriteConfirmation", query, StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadAsync_FirstPage_ReturnsTheCreationWithOnlyTheReadableLeafAndMoreEntries(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await JournalRig.StartAsync(Server, databaseLevel, efLevel, observed: true);
        var subject = await NamedSubject.ArrangeDeletedAsync(rig);

        // Act
        var first = await subject.Journal.ReadAsync(
            ScimJournalValues.AuditScope,
            "User",
            subject.Id,
            0,
            1,
            null,
            null,
            TestCancellationToken);

        // Assert
        Assert.True(first.HasMore);
        var entry = Assert.Single(first.Entries);
        Assert.Equal(["name.givenName"], entry.ChangedPaths);
        Assert.Null(entry.Values["name.givenName"].Before);
        Assert.Equal(
            "Anna",
            Assert
                .NotNull(entry.Values["name.givenName"].After)
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadAsync_NextPageAfterTheCreation_ReturnsTheDeletionWithTheLeafBeforeIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await JournalRig.StartAsync(Server, databaseLevel, efLevel, observed: true);
        var subject = await NamedSubject.ArrangeDeletedAsync(rig);
        var first = await subject.Journal.ReadAsync(
            ScimJournalValues.AuditScope,
            "User",
            subject.Id,
            0,
            1,
            null,
            null,
            TestCancellationToken);

        var revision = first.Entries.Single()
            .Revision;

        // Act
        var next = await subject.Journal.ReadAsync(
            ScimJournalValues.AuditScope,
            "User",
            subject.Id,
            revision,
            1,
            rig.Clock.GetUtcNow(),
            null,
            TestCancellationToken);

        // Assert
        Assert.False(next.HasMore);
        var deletion = Assert.Single(next.Entries);
        Assert.Equal("delete", deletion.Operation);
        Assert.Equal(
            "Anna",
            Assert
                .NotNull(deletion.Values["name.givenName"].Before)
                .GetString());

        Assert.Null(deletion.Values["name.givenName"].After);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_UserWithAnUncapturedLeaf_NeverJournalsTheUncapturedValueAndHidesTheUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await JournalRig.StartAsync(Server, databaseLevel, efLevel, observed: true);
        var subject = await NamedSubject.ArrangeCreatedAsync(rig);
        rig.Clock.Advance(TimeSpan.FromMinutes(1));

        // Act
        await subject.Store.DeleteAsync(
            ScimJournalValues.AuditScope,
            UserType,
            subject.Id,
            null,
            TestCancellationToken);

        // Assert
        Assert.All(
            await rig
                .Db
                .Set<ScimJournalEntry>()
                .ToListAsync(TestCancellationToken),
            item => Assert.DoesNotContain(
                "secret-surname",
                item.ReleasedValues ?? string.Empty,
                StringComparison.Ordinal));

        Assert.Null(
            await subject.Store.GetAsync(ScimJournalValues.AuditScope, UserType, subject.Id, TestCancellationToken));
    }

    /// <summary>
    /// A user named Anna with a secret surname, journaled under a policy that captures and reveals only the given
    /// name, created and one minute later deleted.
    /// </summary>
    private sealed class NamedSubject
    {
        private NamedSubject(
            EfScimStore<DbContext> store,
            EfScimJournal<DbContext> journal,
            string id
        )
        {
            Store = store;
            Journal = journal;
            Id = id;
        }

        internal EfScimStore<DbContext> Store { get; }

        internal EfScimJournal<DbContext> Journal { get; }

        internal string Id { get; }

        internal static async Task<NamedSubject> ArrangeCreatedAsync(
            JournalRig rig
        )
        {
            var policy = new AuditPolicy();
            var store = rig.Store(policy);
            var input = ScimResourceInputValidator.Parse(
                """
                    {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"test",
                     "name":{"givenName":"Anna","familyName":"secret-surname"}}
                    """u8.ToArray(),
                UserType);

            var created = await store.CreateAsync(ScimJournalValues.AuditScope, UserType, input, TestCancellationToken);

            return new NamedSubject(store, rig.Journal(store, policy), IdOf(created));
        }

        internal static async Task<NamedSubject> ArrangeDeletedAsync(
            JournalRig rig
        )
        {
            var subject = await ArrangeCreatedAsync(rig);
            rig.Clock.Advance(TimeSpan.FromMinutes(1));
            await subject.Store.DeleteAsync(
                ScimJournalValues.AuditScope,
                UserType,
                subject.Id,
                null,
                TestCancellationToken);

            return subject;
        }
    }
}
