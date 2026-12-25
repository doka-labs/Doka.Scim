using Doka.Scim.Protocol.Importing;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// The guards of a file run: the configured channel decides its role, an unresolved key withholds the removals, and
/// a record whose field fails its conversion reports only itself.
/// </summary>
public abstract partial class ScimFileChannelSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ExtraSourceCompleteFileWithAnAmbiguousKey_WithholdsTheClearing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        await lab.CreateUserAsync(ScimUser("anna", "e-1", null), cancellationToken);
        await lab.CreateUserAsync(ScimUser("anne", "e-1", null), cancellationToken);
        var unlisted = await lab.CreateUserAsync(ScimUser("ben", "e-2", null), cancellationToken);
        await lab.RunAsync(
            Extra(),
            Snapshot([Extra(1, "e-2", "fr-FR", "C-2")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Act
        var report = await lab.RunAsync(
            Extra(),
            Snapshot([Extra(1, "e-1", "de-DE", "C-1")]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.AmbiguousTarget)], Rows(report));
        Assert.True(report.UserRemovalsWithheld);
        Assert.Empty(Removals(report));
        Assert.Equal(
            "fr-FR",
            Text(await GetAsync(lab, ScimIdentityResourceTypes.User, unlisted, cancellationToken), "locale"));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ExtraSourceChangesRecordWithoutAMappedField_KeepsThatField(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var id = await lab.CreateUserAsync(ScimUser("anna", "e-1", "Engineer"), cancellationToken);
        await lab.RunAsync(
            Extra(),
            Snapshot([Extra(1, "e-1", "de-DE", "C-1")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Act
        var report = await lab.RunAsync(
            Extra(),
            Snapshot([Raw(1, """{"number":"e-1","locale":"fr-FR"}""")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.Updated)], Rows(report));
        var user = await GetAsync(lab, ScimIdentityResourceTypes.User, id, cancellationToken);
        Assert.Equal(("fr-FR", "Engineer", "C-1"), (Text(user, "locale"), Text(user, "title"), CostCenter(user)));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ExtraSourceCompleteRecordWithoutAMappedField_ClearsItOnlyWhereTheChannelWroteIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var own = await lab.CreateUserAsync(ScimUser("anna", "e-1", "Engineer"), cancellationToken);
        var other = await lab.CreateUserAsync(ScimUser("ben", "e-2", "Analyst", costCenter: "C-2"), cancellationToken);

        await lab.RunAsync(
            Extra(),
            Snapshot([Extra(1, "e-1", "de-DE", "C-1")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        await lab.RunAsync(
            LocaleOnly(),
            Snapshot([Extra(1, "e-2", "fr-FR", "C-9")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Act
        var report = await lab.RunAsync(
            Extra(),
            Snapshot(
            [
                Raw(1, """{"number":"e-1","locale":"de-DE"}"""),
                Raw(2, """{"number":"e-2","locale":"fr-FR","cost":null}"""),
            ]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.Updated), (2L, ScimSourceSyncOutcome.Unchanged)], Rows(report));
        var cleared = await GetAsync(lab, ScimIdentityResourceTypes.User, own, cancellationToken);
        var kept = await GetAsync(lab, ScimIdentityResourceTypes.User, other, cancellationToken);
        Assert.Equal(("de-DE", null), (Text(cleared, "locale"), CostCenter(cleared)));
        Assert.Equal(("fr-FR", "C-2"), (Text(kept, "locale"), CostCenter(kept)));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_FailedKeySearch_ReportsTheRecordAndWithholdsTheRemovals(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna"), User(2, "1002", "ben"), User(3, "1003", "cleo")]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        lab.BeforeAccess = FailSearch(2, ScimHttpStatusCodes.Forbidden);

        // Act
        var report = await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna"), User(2, "1002", "ben")]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Assert
        Assert.Equal([(2L, ScimSourceSyncOutcome.Denied), (1L, ScimSourceSyncOutcome.Unchanged)], Rows(report));

        Assert.True(report.UserRemovalsWithheld);
        Assert.Empty(Removals(report));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_RefusedInventorySearch_WithholdsTheRemovals(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna"), User(2, "1002", "ben")]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        lab.BeforeAccess = FailSearch(2, ScimHttpStatusCodes.Forbidden);

        // Act
        var report = await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna")]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.Unchanged)], Rows(report));
        Assert.True(report.UserRemovalsWithheld);
        Assert.Equal(0, report.PlannedUserRemovals);
        Assert.Empty(Removals(report));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ConverterReturningAValueNestedTooDeep_ReportsTheRecordAsInvalidRow(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        using var converted = JsonDocument.Parse(
            new string('[', 70) + "0" + new string(']', 70),
            new JsonDocumentOptions { MaxDepth = 80 });

        var tooDeep = converted.RootElement.Clone();
        var channel = new ScimFileChannel(
            ScimFileLab.MainChannel,
            new ScimFileResource(
                new ScimImportMap(
                    ScimFileLab.UserType,
                    [
                        new ScimImportField(["login"], new ScimFilterPath(null, "userName", null)),
                        new ScimImportField(["given"], new ScimFilterPath(null, "displayName", null), _ => tooDeep),
                    ]),
                ["number"]),
            ScimSourceRemoval.Deactivate);

        // Act
        var report = await lab.RunAsync(
            channel,
            Snapshot([User(1, "1001", "anna"), Raw(2, """{"number":"1002","login":"ben"}""")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.InvalidRow), (2L, ScimSourceSyncOutcome.Created)], Rows(report));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ChannelThatMayNeitherCreateNorPatch_ThrowsAndWritesNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => RunAsChannelAsync(lab, ScimFileLab.ReadOnlyChannel));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Empty(await ReadAsync(lab, null, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ChannelThatIsNoFile_Throws403AndWritesNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => RunAsChannelAsync(lab, ScimFileLab.RestChannel));

        // Assert
        Assert.Equal(
            ScimHttpStatusCodes.Forbidden,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.Empty(await ReadAsync(lab, null, cancellationToken));
    }

    [Theory]
    [DatabaseLines(1)]
    [DatabaseLines(2)]
    public async Task RunAsync_UnavailableSearch_EndsTheRunWithTheErrorAndWritesNothing(
        int databaseLevel,
        int efLevel,
        int failed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna"), User(2, "1002", "ben")]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        var before = await ReadAsync(lab, null, cancellationToken);
        lab.BeforeAccess = FailSearch(failed, ScimHttpStatusCodes.ServiceUnavailable);

        // Act
        var error = await Record.ExceptionAsync(() => RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna-renamed")]),
            ScimSourceSyncMode.Complete,
            cancellationToken));

        // Assert
        Assert.Equal(
            ScimHttpStatusCodes.ServiceUnavailable,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.Equal(before, await ReadAsync(lab, null, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_UnavailableWrite_EndsTheRunWithTheErrorInsteadOfAConflictPerRecord(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        lab.BeforeAccess = (operation, _) => operation == ScimProvisioningOperation.Create
            ? throw new ScimProtocolException(ScimHttpStatusCodes.InternalServerError, null, "Store fault.")
            : Task.CompletedTask;

        // Act
        var error = await Record.ExceptionAsync(() => RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna"), User(2, "1002", "ben")]),
            ScimSourceSyncMode.Changes,
            cancellationToken));

        // Assert
        Assert.Equal(
            ScimHttpStatusCodes.InternalServerError,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.Empty(await ReadAsync(lab, null, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_MoreRecordsThanTheClientSearchBudget_ResolvesEveryKey(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var records = lab.SearchRate.Client.Capacity * 3;

        // Act
        var report = await RunAsync(
            lab,
            Snapshot(
                Enumerable
                    .Range(1, records)
                    .Select(index => User(index, "n-" + index, "user" + index))

                    // WHY: The fluent chain stays an explicit materialization instead of a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray()),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Assert
        Assert.All(report.Results, result => Assert.Equal(ScimSourceSyncOutcome.Created, result.Outcome));
        Assert.Equal(records, report.Results.Length);
    }

    /// <summary>Runs a complete file with one User record as the channel with the id.</summary>
    private static Task<ScimSourceSyncReport> RunAsChannelAsync(
        ScimFileLab lab,
        string channelId
    ) => lab.RunAsync(
        new ScimFileChannel(
            channelId,
            Definition()
                .Users,
            ScimSourceRemoval.Deactivate),
        Snapshot([User(1, "1001", "anna")]),
        ScimSourceSyncMode.Complete,
        TestContext.Current.CancellationToken);

    /// <summary>Fails the search of the channel identity with the given one-based number with the status.</summary>
    /// <remarks>
    ///     Each operation authorizes the channel identity twice: when it starts and again before it reads.
    /// </remarks>
    private static Func<ScimProvisioningOperation, CancellationToken, Task> FailSearch(
        int failed,
        int status
    )
    {
        var authorizations = 0;

        return (operation, _) => operation == ScimProvisioningOperation.Search
            && Interlocked.Increment(ref authorizations) == failed * 2 - 1
                ? throw new ScimProtocolException(status, null, "The search failed.")
                : Task.CompletedTask;
    }
}
