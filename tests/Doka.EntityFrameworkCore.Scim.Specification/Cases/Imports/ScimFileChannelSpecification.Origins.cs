using Doka.Scim.Protocol.Importing;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// A complete run of an extra source clears a field only where the channel still wrote its current value when the write
/// runs, per type value and per sub-attribute.
/// </summary>
public abstract partial class ScimFileChannelSpecification<TServer>
{
    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task RunAsync_OwnUntypedAndForeignTypedEmail_ClearsOnlyTheOwnOne(
        int databaseLevel,
        int efLevel,
        bool listed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken, sharedWriters: true);
        var id = await ClientUserAsync(lab, "e-1", string.Empty, cancellationToken);
        await ChangeAsync(lab, """{"number":"e-1","emails":[{"value":"own@example"}]}""", cancellationToken);
        await lab.PatchAsAsync(
            ScimFileLab.WorkChannel,
            ScimFileLab.UserType,
            id,
            """{"op":"add","path":"emails","value":[{"type":"work","value":"w@example"}]}""",
            cancellationToken);

        // Act
        var report = await CompleteAsync(lab, cancellationToken, Listed(listed, """{"number":"e-1"}"""));

        // Assert
        Assert.Equal(
            ClearedOutcome(listed),
            Assert.Single(report.Results)
                .Outcome);

        Assert.Equal(["work=w@example"], await EmailsAsync(lab, id, cancellationToken));
        Assert.Contains(
            "emails[type eq \"work\"]=" + ScimFileLab.WorkChannel,
            await lab.OriginsAsync(id, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ListedRowWithoutItsOwnTypedEmail_ClearsThatEmail(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken, sharedWriters: true);
        var id = await ClientUserAsync(lab, "e-1", string.Empty, cancellationToken);
        await ChangeAsync(
            lab,
            """{"number":"e-1","emails":[{"type":"work","value":"w@example"}]}""",
            cancellationToken);

        // Act
        var report = await CompleteAsync(lab, cancellationToken, """{"number":"e-1"}""");

        // Assert
        Assert.Equal(
            ScimSourceSyncOutcome.Updated,
            Assert.Single(report.Results)
                .Outcome);

        Assert.Empty(await EmailsAsync(lab, id, cancellationToken));
    }

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task RunAsync_ForeignEmailOfAHigherRank_StaysWhileTheOwnFieldsAreCleared(
        int databaseLevel,
        int efLevel,
        bool listed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken, sharedWriters: true);
        var id = await ClientUserAsync(lab, "e-1", string.Empty, cancellationToken);
        await ChangeAsync(
            lab,
            """{"number":"e-1","cost":"C-1","emails":[{"type":"work","value":"w@example"}]}""",
            cancellationToken);

        await lab.PatchAsAsync(
            ScimFileLab.LeadingChannel,
            ScimFileLab.UserType,
            id,
            """{"op":"add","path":"emails","value":[{"type":"home","value":"h@example"}]}""",
            cancellationToken);

        // Act
        var report = await CompleteAsync(lab, cancellationToken, Listed(listed, """{"number":"e-1"}"""));

        // Assert
        Assert.Equal(
            ClearedOutcome(listed),
            Assert.Single(report.Results)
                .Outcome);

        Assert.Equal(["home=h@example"], await EmailsAsync(lab, id, cancellationToken));
        Assert.Null(StoredCostCenter(await GetAsync(lab, ScimFileLab.UserType, id, cancellationToken)));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_CompleteRecordWithOneEmailType_KeepsTheForeignTypeAndItsOrigin(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken, sharedWriters: true);
        var id = await ClientUserAsync(
            lab,
            "e-1",
            ",\"emails\":[{\"type\":\"home\",\"value\":\"h@example\"}]",
            cancellationToken);

        await ChangeAsync(lab, """{"number":"e-1","cost":"C-1"}""", cancellationToken);
        var row = """{"number":"e-1","cost":"C-1","emails":[{"type":"work","value":"w@example"}]}""";

        // Act
        var report = await CompleteAsync(lab, cancellationToken, row);
        var journal = await lab.ReadJournalAsync(cancellationToken);
        var repeated = await CompleteAsync(lab, cancellationToken, row);

        // Assert
        Assert.Equal(
            (ScimSourceSyncOutcome.Updated, ScimSourceSyncOutcome.Unchanged),
            (Assert.Single(report.Results)
                .Outcome, Assert.Single(repeated.Results)
                .Outcome));

        Assert.Equal(["home=h@example", "work=w@example"], await EmailsAsync(lab, id, cancellationToken));
        var origins = await lab.OriginsAsync(id, cancellationToken);
        Assert.Contains("emails[type eq \"home\"]=" + ScimFileLab.ClientChannel, origins);
        Assert.Contains("emails[type eq \"work\"]=" + ScimFileLab.ExtraChannel, origins);
        Assert.Equal(journal.Count, (await lab.ReadJournalAsync(cancellationToken)).Count);
    }

    [Theory]
    [DatabaseLines("""{"number":"e-1"}""", null)]
    [DatabaseLines("""{"number":"e-1","name":{"givenName":"New"}}""", "New")]
    public async Task RunAsync_CompleteRecordWithoutTheNameOrWithPartOfIt_KeepsTheForeignPart(
        int databaseLevel,
        int efLevel,
        string row,
        string? given
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken, sharedWriters: true);
        var id = await ClientUserAsync(lab, "e-1", ",\"name\":{\"familyName\":\"Client\"}", cancellationToken);
        await ChangeAsync(lab, """{"number":"e-1","name":{"givenName":"File","middleName":"M"}}""", cancellationToken);

        // Act
        await CompleteAsync(lab, cancellationToken, row);

        // Assert
        var name = (await GetAsync(lab, ScimFileLab.UserType, id, cancellationToken)).GetProperty("name");
        Assert.Equal(
            ("Client", given, false),
            (Text(name, "familyName"), Text(name, "givenName"), name.TryGetProperty("middleName", out _)));
    }

    [Theory]
    [DatabaseLines(true, "fr-FR")]
    [DatabaseLines(true, "de-DE")]
    [DatabaseLines(false, "fr-FR")]
    [DatabaseLines(false, "de-DE")]
    public async Task RunAsync_EqualRankWritesBeforeTheRemoval_KeepsTheValueAndItsOrigin(
        int databaseLevel,
        int efLevel,
        bool listed,
        string value
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken, sharedWriters: true);
        var id = await ClientUserAsync(lab, "e-1", string.Empty, cancellationToken);
        await ChangeAsync(lab, """{"number":"e-1","locale":"de-DE"}""", cancellationToken);
        BeforeTheFirstPatch(
            lab,

            // WHY: The callback runs inside the file run, and the test awaits that run before the lab is disposed.
            // ReSharper disable once AccessToDisposedClosure
            () => lab.PatchAsAsync(
                ScimFileLab.ClientChannel,
                ScimFileLab.UserType,
                id,
                "{\"op\":\"replace\",\"path\":\"locale\",\"value\":\"" + value + "\"}",
                cancellationToken));

        // Act
        var report = await CompleteAsync(lab, cancellationToken, Listed(listed, """{"number":"e-1"}"""));

        // Assert
        var result = Assert.Single(report.Results);
        Assert.Equal((ScimSourceSyncOutcome.Unchanged, 1), (result.Outcome, result.KeptFields));
        Assert.Equal(value, Text(await GetAsync(lab, ScimFileLab.UserType, id, cancellationToken), "locale"));
        Assert.Contains("locale=" + ScimFileLab.ClientChannel, await lab.OriginsAsync(id, cancellationToken));
    }

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task RunAsync_OneOfTwoOwnFieldsMovedBeforeTheRemoval_ClearsOnlyTheOther(
        int databaseLevel,
        int efLevel,
        bool listed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken, sharedWriters: true);
        var id = await ClientUserAsync(lab, "e-1", string.Empty, cancellationToken);
        await ChangeAsync(lab, """{"number":"e-1","locale":"de-DE","cost":"C-1"}""", cancellationToken);
        BeforeTheFirstPatch(
            lab,

            // WHY: The callback runs inside the file run, and the test awaits that run before the lab is disposed.
            // ReSharper disable once AccessToDisposedClosure
            () => lab.PatchAsAsync(
                ScimFileLab.ClientChannel,
                ScimFileLab.UserType,
                id,
                """{"op":"replace","path":"locale","value":"de-DE"}""",
                cancellationToken));

        // Act
        var report = await CompleteAsync(lab, cancellationToken, Listed(listed, """{"number":"e-1"}"""));

        // Assert
        var result = Assert.Single(report.Results);
        Assert.Equal((ClearedOutcome(listed), 1), (result.Outcome, result.KeptFields));
        var user = await GetAsync(lab, ScimFileLab.UserType, id, cancellationToken);
        Assert.Equal(("de-DE", null), (Text(user, "locale"), StoredCostCenter(user)));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_WriteWithoutAChannelReplacedTheValue_KeepsIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken, sharedWriters: true);
        var id = await ClientUserAsync(lab, "e-1", string.Empty, cancellationToken);
        await ChangeAsync(lab, """{"number":"e-1","locale":"de-DE"}""", cancellationToken);
        await lab.PatchAsAsync(
            null,
            ScimFileLab.UserType,
            id,
            """{"op":"replace","path":"locale","value":"fr-FR"}""",
            cancellationToken);

        // Act
        await CompleteAsync(lab, cancellationToken);

        // Assert
        Assert.Equal("fr-FR", Text(await GetAsync(lab, ScimFileLab.UserType, id, cancellationToken), "locale"));
        Assert.DoesNotContain("locale=" + ScimFileLab.ExtraChannel, await lab.OriginsAsync(id, cancellationToken));
    }

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task RunAsync_ChannelWithoutReadRights_ClearsItsOwnEmailTypes(
        int databaseLevel,
        int efLevel,
        bool listed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken, sharedWriters: true);
        var id = await ClientUserAsync(lab, "e-1", string.Empty, cancellationToken);
        await ChangeAsync(
            lab,
            """{"number":"e-1","emails":[{"value":"own@example"},{"type":"work","value":"w@example"}]}""",
            cancellationToken);

        lab.CanReadField = (_, path) => !path.StartsWith("emails", StringComparison.Ordinal);

        // Act
        var report = await CompleteAsync(lab, cancellationToken, Listed(listed, """{"number":"e-1"}"""));

        // Assert
        Assert.Equal(
            ClearedOutcome(listed),
            Assert.Single(report.Results)
                .Outcome);

        Assert.Empty(await EmailsAsync(lab, id, cancellationToken));
    }

    [Theory]
    [DatabaseLines("""{"id":"g-1"}""", false)]
    [DatabaseLines("""{"id":"g-1","members":[]}""", false)]
    [DatabaseLines("""{"id":"g-1","members":["e-1"]}""", true)]
    public async Task RunAsync_CompleteGroupRecord_KeepsTheForeignMembersOfAnotherType(
        int databaseLevel,
        int efLevel,
        string row,
        bool keepsUser
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken, sharedWriters: true);
        var user = await ClientUserAsync(lab, "e-1", string.Empty, cancellationToken);
        var nested = await ClientGroupAsync(lab, "g-2", string.Empty, cancellationToken);
        var group = await ClientGroupAsync(lab, "g-1", string.Empty, cancellationToken);
        await RunGroupAsync(lab, """{"id":"g-1","members":["e-1"]}""", ScimSourceSyncMode.Changes, cancellationToken);

        await lab.PatchAsAsync(
            ScimFileLab.ClientChannel,
            ScimIdentityResourceTypes.Group,
            group,
            "{\"op\":\"add\",\"path\":\"members\",\"value\":[{\"value\":\"" + nested + "\"}]}",
            cancellationToken);

        // Act
        await RunGroupAsync(lab, row, ScimSourceSyncMode.Complete, cancellationToken);

        // Assert
        string[] expected = keepsUser
            ? [nested, user]
            : [nested];

        Assert.Equal(expected.Order(StringComparer.Ordinal), await MembersAsync(lab, group, cancellationToken));

        Assert.Contains(
            "members[type eq \"Group\"]=" + ScimFileLab.ClientChannel,
            (await lab.OriginsAsync(group, cancellationToken)).Select(origin => origin.Replace(
                "\"group\"",
                "\"Group\"",
                StringComparison.Ordinal)));
    }

    /// <summary>
    ///     Maps number to the key, and locale, cost, name and emails to the fields the extra file shares with others.
    /// </summary>
    private static ScimFileChannel Shared(
        double fieldShare = 0.2,
        int fieldMinimum = 100
    ) => new(
        ScimFileLab.ExtraChannel,
        new ScimFileResource(
            new ScimImportMap(
                ScimFileLab.UserType,
                [
                    new ScimImportField(["locale"], new ScimFilterPath(null, "locale", null)),
                    new ScimImportField(["name"], new ScimFilterPath(null, "name", null)),
                    new ScimImportField(["emails"], new ScimFilterPath(null, "emails", null)),
                    new ScimImportField(
                        ["cost"],
                        new ScimFilterPath(ScimIdentitySchemas.EnterpriseUser.Id, "costCenter", null)),
                ]),
            ["number"]),
        ScimSourceRemoval.Deactivate,
        new ScimFileResource(
            new ScimImportMap(ScimIdentityResourceTypes.Group, []),
            ["id"],
            memberKeysField: ["members"]),
        maximumFieldRemovalShare: fieldShare,
        fieldSafeguardMinimum: fieldMinimum);

    private static ScimSourceSnapshot Records(
        params string[] users
    ) => Snapshot(Parsed(users));

    private static ScimSourceRow[] Parsed(
        string[] records
    ) => records
        .Select((record, index) => new ScimSourceRow(index + 1, JsonElement.Parse(record)))

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static string[] Listed(
        bool listed,
        string record
    ) => listed
        ? [record]
        : [];

    /// <summary>A listed record that loses a field is updated; an unlisted resource is cleared.</summary>
    private static ScimSourceSyncOutcome ClearedOutcome(
        bool listed
    ) => listed
        ? ScimSourceSyncOutcome.Updated
        : ScimSourceSyncOutcome.Cleared;

    private static Task<ScimSourceSyncReport> ChangeAsync(
        ScimFileLab lab,
        string record,
        CancellationToken cancellationToken
    ) => lab.RunAsync(Shared(), Records(record), ScimSourceSyncMode.Changes, cancellationToken);

    private static Task<ScimSourceSyncReport> CompleteAsync(
        ScimFileLab lab,
        CancellationToken cancellationToken,
        params string[] records
    ) => lab.RunAsync(Shared(), Records(records), ScimSourceSyncMode.Complete, cancellationToken);

    /// <summary>Runs one Group record; the user e-1 stays listed without fields.</summary>
    private static Task<ScimSourceSyncReport> RunGroupAsync(
        ScimFileLab lab,
        string record,
        ScimSourceSyncMode mode,
        CancellationToken cancellationToken
    ) => lab.RunAsync(Shared(), Snapshot(Parsed(["""{"number":"e-1"}"""]), Parsed([record])), mode, cancellationToken);

    private static Task<string> ClientUserAsync(
        ScimFileLab lab,
        string key,
        string members,
        CancellationToken cancellationToken
    ) => lab.CreateAsAsync(
        ScimFileLab.ClientChannel,
        ScimFileLab.UserType,
        "{\"schemas\":[\""
        + ScimIdentitySchemas.User.Id
        + "\"],\"userName\":\""
        + key
        + "\",\"externalId\":\""
        + key
        + "\""
        + members
        + "}",
        cancellationToken);

    private static Task<string> ClientGroupAsync(
        ScimFileLab lab,
        string key,
        string members,
        CancellationToken cancellationToken
    ) => lab.CreateAsAsync(
        ScimFileLab.ClientChannel,
        ScimIdentityResourceTypes.Group,
        "{\"schemas\":[\""
        + ScimIdentitySchemas.Group.Id
        + "\"],\"displayName\":\""
        + key
        + "\",\"externalId\":\""
        + key
        + "\""
        + members
        + "}",
        cancellationToken);

    /// <summary>Runs a foreign write once, after the plan of the run and before its first write.</summary>
    private static void BeforeTheFirstPatch(
        ScimFileLab lab,
        Func<Task> write
    )
    {
        var pending = true;
        lab.BeforeAccess = (operation, _) =>
        {
            if (operation != ScimProvisioningOperation.Patch
                || !pending)
            {
                return Task.CompletedTask;
            }

            pending = false;

            return write();
        };
    }

    private static string? StoredCostCenter(
        JsonElement user
    ) => user.TryGetProperty(ScimIdentitySchemas.EnterpriseUser.Id, out var extension)
        ? Text(extension, "costCenter")
        : null;

    /// <summary>Reads the stored emails of a user as type and value, in ordinal order.</summary>
    private static async Task<string[]> EmailsAsync(
        ScimFileLab lab,
        string id,
        CancellationToken cancellationToken
    )
    {
        var user = await GetAsync(lab, ScimFileLab.UserType, id, cancellationToken);

        return user.TryGetProperty("emails", out var emails)
            ? emails
                .EnumerateArray()
                .Select(email => Text(email, "type") + "=" + Text(email, "value"))
                .Order(StringComparer.Ordinal)

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray()
            : [];
    }
}
