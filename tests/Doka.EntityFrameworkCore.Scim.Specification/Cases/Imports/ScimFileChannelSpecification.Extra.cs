using System.Text.Json.Nodes;
using Doka.Scim.Protocol.Importing;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// The file channel as an extra source next to SCIM: it patches only the fields of its map on the users its keys
/// select and never sets externalId; it refuses a channel that is not configured for it.
/// </summary>
public abstract partial class ScimFileChannelSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ExtraSourceRecord_PatchesOnlyItsFieldsAndKeepsTheOthers(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var id = await lab.CreateUserAsync(ScimUser("anna", "e-1", "Engineer"), cancellationToken);

        // Act
        var report = await lab.RunAsync(
            Extra(),
            Snapshot([Extra(1, "e-1", "de-DE", "C-1")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Assert
        var row = Assert.Single(report.Results);
        Assert.Equal(
            (ScimSourceSyncKind.User, (long?)1, id, ScimSourceSyncOutcome.Updated),
            (row.Kind, row.Position, row.ResourceId, row.Outcome));

        var user = await GetAsync(lab, ScimIdentityResourceTypes.User, id, cancellationToken);
        Assert.Equal(
            ("anna", "e-1", "Engineer", "de-DE", "C-1"),
            (Text(user, "userName"), Text(user, "externalId"), Text(user, "title"), Text(user, "locale"), user
                .GetProperty(ScimIdentitySchemas.EnterpriseUser.Id)
                .GetProperty("costCenter")
                .GetString()));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ExtraSourceKeyedByACustomSchemaAttribute_PatchesTheUserAndSetsNoExternalId(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var id = await lab.CreateUserAsync(ScimUser("ben", null, null, "B-7"), cancellationToken);

        // Act
        var report = await lab.RunAsync(
            Extra(new ScimFilterPath(ScimFileLab.BadgeSchema, "badge", null)),
            Snapshot([Extra(1, "B-7", "fr-FR", "C-2")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Assert
        Assert.Equal(
            ScimSourceSyncOutcome.Updated,
            Assert.Single(report.Results)
                .Outcome);

        var user = await GetAsync(lab, ScimIdentityResourceTypes.User, id, cancellationToken);
        Assert.Equal("fr-FR", Text(user, "locale"));
        Assert.False(user.TryGetProperty("externalId", out _));
        Assert.Equal(
            [(id, "User", null)],
            (await ReadAsync(lab, null, cancellationToken)).Select(row => (row.ResourceId, row.ResourceType,
                row.ExternalId)));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ExtraSourceKeyWithoutUser_ReportsMissingTargetAndCreatesNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        await lab.CreateUserAsync(ScimUser("anna", "e-1", null), cancellationToken);

        // Act
        var report = await lab.RunAsync(
            Extra(),
            Snapshot([Extra(1, "e-9", "de-DE", "C-1")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.MissingTarget)], Rows(report));
        Assert.Single(await ReadAsync(lab, null, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ExtraSourceKeyOfSeveralUsers_ReportsAmbiguousTargetAndPatchesNeither(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var first = await lab.CreateUserAsync(ScimUser("anna", "e-1", null), cancellationToken);
        var second = await lab.CreateUserAsync(ScimUser("anne", "e-1", null), cancellationToken);

        // Act
        var report = await lab.RunAsync(
            Extra(),
            Snapshot([Extra(1, "e-1", "de-DE", "C-1")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.AmbiguousTarget)], Rows(report));
        foreach (var id in new[] { first, second })
        {
            var user = await GetAsync(lab, ScimIdentityResourceTypes.User, id, cancellationToken);
            Assert.False(user.TryGetProperty("locale", out _));
        }
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_UnconfiguredChannel_ThrowsInvalidOperationExceptionAndWritesNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var channel = new ScimFileChannel(
            "unknown-file",
            Definition()
                .Users,
            ScimSourceRemoval.Deactivate);

        // Act
        var error = await Record.ExceptionAsync(() => lab.RunAsync(
            channel,
            Snapshot([User(1, "1001", "anna")]),
            ScimSourceSyncMode.Complete,
            cancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Empty(await ReadAsync(lab, null, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_MainSourceKeyedByAnotherAttribute_ThrowsInvalidOperationExceptionAndWritesNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var channel = new ScimFileChannel(
            ScimFileLab.MainChannel,
            new ScimFileResource(
                Definition()
                    .Users.Map,
                ["number"],
                new ScimFilterPath(ScimFileLab.BadgeSchema, "badge", null)),
            ScimSourceRemoval.Deactivate);

        // Act
        var error = await Record.ExceptionAsync(() => lab.RunAsync(
            channel,
            Snapshot([User(1, "1001", "anna")]),
            ScimSourceSyncMode.Complete,
            cancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Empty(await ReadAsync(lab, null, cancellationToken));
    }

    /// <summary>Maps number to the key, locale to locale and cost to the enterprise costCenter.</summary>
    private static ScimFileChannel Extra(
        ScimFilterPath? key = null,
        double? share = 0.2,
        int minimum = 100
    ) => new(
        ScimFileLab.ExtraChannel,
        new ScimFileResource(
            new ScimImportMap(
                ScimFileLab.UserType,
                [
                    new ScimImportField(["locale"], new ScimFilterPath(null, "locale", null)),
                    new ScimImportField(
                        ["cost"],
                        new ScimFilterPath(ScimIdentitySchemas.EnterpriseUser.Id, "costCenter", null)),
                ]),
            ["number"],
            key),
        ScimSourceRemoval.Deactivate,
        maximumRemovalShare: share,
        safeguardMinimum: minimum);

    /// <summary>Maps number to the key and locale to locale, as an earlier version of the extra file did.</summary>
    private static ScimFileChannel LocaleOnly() => new(
        ScimFileLab.ExtraChannel,
        new ScimFileResource(
            new ScimImportMap(
                ScimFileLab.UserType,
                [new ScimImportField(["locale"], new ScimFilterPath(null, "locale", null))]),
            ["number"]),
        ScimSourceRemoval.Deactivate);

    private static ScimSourceRow Extra(
        long position,
        string number,
        string locale,
        string cost
    ) => new(
        position,
        JsonSerializer.SerializeToElement(
            new
            {
                number,
                locale,
                cost,
            }));

    /// <summary>
    ///     Builds the body of a User that a SCIM client creates, with an optional key, title, badge and cost center.
    /// </summary>
    private static string ScimUser(
        string userName,
        string? externalId,
        string? title,
        string? badge = null,
        string? costCenter = null
    )
    {
        var body = new JsonObject
        {
            ["schemas"] = new JsonArray(ScimIdentitySchemas.User.Id, ScimFileLab.BadgeSchema),
            ["userName"] = userName,
        };

        if (externalId is not null)
        {
            body["externalId"] = externalId;
        }

        if (title is not null)
        {
            body["title"] = title;
        }

        if (badge is not null)
        {
            body[ScimFileLab.BadgeSchema] = new JsonObject { ["badge"] = badge };
        }

        if (costCenter is not null)
        {
            body["schemas"]
                ?.AsArray()
                .Add(ScimIdentitySchemas.EnterpriseUser.Id);

            body[ScimIdentitySchemas.EnterpriseUser.Id] = new JsonObject { ["costCenter"] = costCenter };
        }

        return body.ToJsonString();
    }

    private static string? Text(
        JsonElement resource,
        string name
    ) => resource.TryGetProperty(name, out var value)
        ? value.GetString()
        : null;

    private static string? CostCenter(
        JsonElement resource
    ) => resource.TryGetProperty(ScimIdentitySchemas.EnterpriseUser.Id, out var enterprise)
        && enterprise.TryGetProperty("costCenter", out var value)
            ? value.GetString()
            : null;
}
