using Doka.Scim.Protocol.Importing;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// A complete run of the file channel as an extra source clears the fields it wrote on the users it no longer lists,
/// within the safeguard, and only from the origins its own channel resolution finds.
/// </summary>
public abstract partial class ScimFileChannelSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ExtraSourceCompleteFile_ClearsOnlyItsFieldsOfTheUnlistedUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var listed = await lab.CreateUserAsync(ScimUser("anna", "e-1", "Engineer"), cancellationToken);
        var unlisted = await lab.CreateUserAsync(
            ScimUser("ben", "e-2", "Analyst", costCenter: "C-2"),
            cancellationToken);

        await lab.RunAsync(
            Extra(),
            Snapshot([Extra(1, "e-1", "de-DE", "C-1")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // WHY: The extra channel writes only the locale of the unlisted user, whose cost center a SCIM client set.
        await lab.RunAsync(
            LocaleOnly(),
            Snapshot([Extra(1, "e-2", "fr-FR", "C-9")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Act
        var report = await lab.RunAsync(
            Extra(),
            Snapshot([Extra(1, "e-1", "de-DE", "C-1")]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.Unchanged)], Rows(report));
        var removal = Assert.Single(report.Results, result => result.Position is null);
        Assert.Equal(
            (ScimSourceSyncKind.User, (long?)null, unlisted, ScimSourceSyncOutcome.Cleared),
            (removal.Kind, removal.Position, removal.ResourceId, removal.Outcome));

        var cleared = await GetAsync(lab, ScimIdentityResourceTypes.User, unlisted, cancellationToken);
        Assert.False(cleared.TryGetProperty("locale", out _));
        Assert.Equal(
            ("ben", "e-2", "Analyst", "C-2"),
            (Text(cleared, "userName"), Text(cleared, "externalId"), Text(cleared, "title"), cleared
                .GetProperty(ScimIdentitySchemas.EnterpriseUser.Id)
                .GetProperty("costCenter")
                .GetString()));

        Assert.Equal(
            "de-DE",
            Text(await GetAsync(lab, ScimIdentityResourceTypes.User, listed, cancellationToken), "locale"));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ExtraSourceCompleteFile_KeepsTheFieldsTheMainSourceWrote(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        await RunAsync(lab, Snapshot([User(1, "e-1", "anna")]), ScimSourceSyncMode.Changes, cancellationToken);
        var id = Assert.Single(await ReadAsync(lab, null, cancellationToken))
            .ResourceId;

        await lab.RunAsync(
            Extra(),
            Snapshot([Extra(1, "e-1", "de-DE", "C-1")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Act
        var report = await lab.RunAsync(Extra(), Snapshot([]), ScimSourceSyncMode.Complete, cancellationToken);

        // Assert
        var removal = Assert.Single(report.Results);
        Assert.Equal(
            (ScimSourceSyncKind.User, (long?)null, id, ScimSourceSyncOutcome.Cleared),
            (removal.Kind, removal.Position, removal.ResourceId, removal.Outcome));

        var user = await GetAsync(lab, ScimIdentityResourceTypes.User, id, cancellationToken);
        Assert.Equal(
            ("anna", "e-1", "Given e-1", null, false),
            (Text(user, "userName"), Text(user, "externalId"), user
                .GetProperty("name")
                .GetProperty("givenName")
                .GetString(), Text(user, "locale"), user.TryGetProperty(ScimIdentitySchemas.EnterpriseUser.Id, out _)));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ExtraSourceChangesFile_ClearsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        await lab.CreateUserAsync(ScimUser("anna", "e-1", null), cancellationToken);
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
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Assert
        Assert.Empty(Removals(report));
        Assert.Equal(
            "fr-FR",
            Text(await GetAsync(lab, ScimIdentityResourceTypes.User, unlisted, cancellationToken), "locale"));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ExtraSourceClearsAboveTheSafeguard_WritesNothingAndReportsBlocked(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        for (var index = 1; index <= 5; index++)
        {
            await lab.CreateUserAsync(ScimUser("user" + index, "e-" + index, null), cancellationToken);
        }

        await lab.RunAsync(
            Extra(),
            Snapshot(
                Enumerable
                    .Range(1, 5)
                    .Select(index => Extra(index, "e-" + index, "de-DE", "C-1"))

                    // WHY: The fluent chain stays an explicit materialization instead of a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray()),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        var before = await ReadAsync(lab, null, cancellationToken);

        // Act
        var report = await lab.RunAsync(
            Extra(share: 0.2, minimum: 5),
            Snapshot(
                [Extra(1, "e-1", "de-DE", "C-1"), Extra(2, "e-2", "de-DE", "C-1"), Extra(3, "e-3", "de-DE", "C-1")]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Assert
        Assert.True(report.Blocked);
        Assert.Equal(2, report.PlannedUserRemovals);
        Assert.Empty(report.Results);
        Assert.Equal(before, await ReadAsync(lab, null, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ExtraSourceClearsBelowTheSafeguardShare_ClearsThem(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        for (var index = 1; index <= 5; index++)
        {
            await lab.CreateUserAsync(ScimUser("user" + index, "e-" + index, null), cancellationToken);
        }

        await lab.RunAsync(
            Extra(),
            Snapshot(
                Enumerable
                    .Range(1, 5)
                    .Select(index => Extra(index, "e-" + index, "de-DE", "C-1"))

                    // WHY: The fluent chain stays an explicit materialization instead of a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray()),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Act
        var report = await lab.RunAsync(
            Extra(share: 0.2, minimum: 5),
            Snapshot(
                Enumerable
                    .Range(1, 4)
                    .Select(index => Extra(index, "e-" + index, "de-DE", "C-1"))

                    // WHY: The fluent chain stays an explicit materialization instead of a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray()),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Assert
        Assert.False(report.Blocked);
        Assert.Equal([(ScimSourceSyncKind.User, ScimSourceSyncOutcome.Cleared)], Removals(report));
        var cleared = Assert.Single(report.Results, result => result.Position is null)
            .ResourceId;

        var user = await GetAsync(lab, ScimIdentityResourceTypes.User, cleared ?? string.Empty, cancellationToken);
        Assert.Equal(("e-5", null), (Text(user, "externalId"), Text(user, "locale")));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ExtraSourceCompleteFileWithoutFieldOrigins_ThrowsInvalidOperationException(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        await lab.CreateUserAsync(ScimUser("anna", "e-1", null), cancellationToken);
        lab.RecordsOrigins = false;

        // Act
        var error = await Record.ExceptionAsync(() => lab.RunAsync(
            Extra(),
            Snapshot([Extra(1, "e-1", "de-DE", "C-1")]),
            ScimSourceSyncMode.Complete,
            cancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ExtraSourceCompleteFileOnAHostWithoutResolver_ClearsTheFieldsInTheChannelInventory(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken, hostResolver: false);
        var unlisted = await lab.CreateUserAsync(ScimUser("ben", "e-2", "Analyst"), cancellationToken);
        await lab.RunAsync(
            Extra(),
            Snapshot([Extra(1, "e-2", "fr-FR", "C-9")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Act
        var report = await lab.RunAsync(Extra(), Snapshot([]), ScimSourceSyncMode.Complete, cancellationToken);

        // Assert
        var removal = Assert.Single(report.Results);
        Assert.Equal(
            (ScimSourceSyncKind.User, (long?)null, unlisted, ScimSourceSyncOutcome.Cleared),
            (removal.Kind, removal.Position, removal.ResourceId, removal.Outcome));

        var cleared = await GetAsync(lab, ScimIdentityResourceTypes.User, unlisted, cancellationToken);
        Assert.False(cleared.TryGetProperty("locale", out _));
        Assert.Null(CostCenter(cleared));
    }
}
