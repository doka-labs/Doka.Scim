namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimChannelEqualValueSpecification<TServer>
{
    private const string Note = ScimEqualValueResource.Extension + ":note";

    private const string StoredWork =
        """[{"type":"work","value":"a@w.example","primary":true},{"type":"work","value":"b@w.example"}]""";

    [Theory]
    [DatabaseLines("label", "\"Caf\u00e9\"", "\"CAFE\u0301\"", "put")]
    [DatabaseLines("label", "\"Caf\u00e9\"", "\"CAFE\u0301\"", "replace")]
    [DatabaseLines("label", "\"Caf\u00e9\"", "\"CAFE\u0301\"", "replace-object")]
    [DatabaseLines("label", "\"Caf\u00e9\"", "\"CAFE\u0301\"", "add-object")]
    [DatabaseLines("weight", "1.0", "1.00", "put")]
    [DatabaseLines("weight", "1.0", "1.00", "replace")]
    [DatabaseLines("tags", Tags, "[\"TWO\",\"one\",\"two\"]", "put")]
    [DatabaseLines("tags", Tags, "[\"TWO\",\"one\",\"two\"]", "replace")]
    public async Task WriteAsync_ReadOnlyFieldWithAnEqualValueNextToAnotherChange_KeepsTheStoredValue(
        int databaseLevel,
        int efLevel,
        string field,
        string stored,
        string sent,
        string form
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Granted(Note);
        var scim = ScimChannelHarness.Scope(fields, "scim");
        var id = ScimChannelHarness.Id(
            await ScimChannelHarness.CreateAsync(
                host,
                scim,
                User(field, stored),
                cancellationToken,
                ScimEqualValueResource.Type));

        // Act
        var answer = await WriteAsync(
            host,
            File(fields, ScimEqualValueResource.Type),
            id,
            form,
            field,
            sent,
            cancellationToken);

        // Assert
        var read = await ScimChannelHarness.GetAsync(host, scim, id, cancellationToken, ScimEqualValueResource.Type);
        Assert.Equal((stored, stored), (Raw(answer, field), Raw(read, field)));
        Assert.Equal("\"changed\"", Raw(read, "note"));
        Assert.Contains(
            await ScimChannelHarness.OriginsAsync(host, scim, id, cancellationToken),
            origin => origin.EndsWith(field + "=scim", StringComparison.Ordinal));
    }

    [Theory]
    [DatabaseLines("[\"one\",\"one\",\"two\"]")]
    [DatabaseLines("[\"one\",\"two\"]")]
    [DatabaseLines("[\"one\",\"two\",\"three\"]")]
    public async Task ReplaceAsync_ReadOnlyListWithOtherElements_RejectsWith403(
        int databaseLevel,
        int efLevel,
        string sent
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Granted(Note);
        var scim = ScimChannelHarness.Scope(fields, "scim");
        var id = ScimChannelHarness.Id(
            await ScimChannelHarness.CreateAsync(
                host,
                scim,
                User("tags", Tags),
                cancellationToken,
                ScimEqualValueResource.Type));

        // Act
        var failure = await Record.ExceptionAsync(() => ScimChannelHarness.ReplaceAsync(
            host,
            File(fields, ScimEqualValueResource.Type),
            id,
            User("tags", sent, "\"changed\""),
            cancellationToken,
            ScimEqualValueResource.Type));

        // Assert
        Assert.Equal(
            ScimHttpStatusCodes.Forbidden,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);
    }

    [Theory]
    [DatabaseLines(
        """[{"type":"work","value":"B@w.example"},{"type":"work","value":"a@w.example","primary":true}]""",
        """{"type":"home","value":"new@h.example"}""",
        true)]
    [DatabaseLines(
        """[{"type":"work","value":"B@w.example"},{"type":"work","value":"a@w.example","primary":false}]""",
        """{"type":"home","value":"new@h.example","primary":true}""",
        false)]
    public async Task ReplaceAsync_ReadOnlyTypeValueInAnotherOrder_KeepsTheStoredElements(
        int databaseLevel,
        int efLevel,
        string sent,
        string own,
        bool primary
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Granted("emails[type eq \"home\"]");
        var scim = ScimChannelHarness.Scope(fields, "scim");
        var id = ScimChannelHarness.Id(
            await ScimChannelHarness.CreateAsync(
                host,
                scim,
                Emails(StoredWork),
                cancellationToken,
                ScimEqualValueResource.Type));

        // Act
        await ScimChannelHarness.ReplaceAsync(
            host,
            File(fields, ScimEqualValueResource.Type),
            id,
            Emails(sent[..^1] + "," + own + "]"),
            cancellationToken,
            ScimEqualValueResource.Type);

        // Assert
        var read = await ScimChannelHarness.GetAsync(host, scim, id, cancellationToken, ScimEqualValueResource.Type);
        Assert.Equal(["a@w.example", "b@w.example", "new@h.example"], EmailValues(read));
        Assert.Equal(
            primary,
            read
                .Resource
                .GetProperty("emails")[0]
                .GetProperty("primary")
                .GetBoolean());
    }

    [Theory]
    [DatabaseLines("""[{"type":"work","value":"a@w.example"},{"type":"work","value":"b@w.example","primary":true}]""")]
    [DatabaseLines("""[{"type":"work","value":"a@w.example"},{"type":"work","value":"b@w.example"}]""")]
    public async Task ReplaceAsync_PrimaryMovedInAReadOnlyTypeValue_RejectsWith403(
        int databaseLevel,
        int efLevel,
        string sent
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Granted("emails[type eq \"home\"]");
        var scim = ScimChannelHarness.Scope(fields, "scim");
        var id = ScimChannelHarness.Id(
            await ScimChannelHarness.CreateAsync(
                host,
                scim,
                Emails(StoredWork),
                cancellationToken,
                ScimEqualValueResource.Type));

        // Act
        var failure = await Record.ExceptionAsync(() => ScimChannelHarness.ReplaceAsync(
            host,
            File(fields, ScimEqualValueResource.Type),
            id,
            Emails(sent),
            cancellationToken,
            ScimEqualValueResource.Type));

        // Assert
        Assert.Equal(
            ScimHttpStatusCodes.Forbidden,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_ReadOnlySubAttributeOfAWritableElement_KeepsItsStoredSpelling(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Granted("emails.value", "emails.primary");
        var scim = ScimChannelHarness.Scope(fields, "scim");
        var id = ScimChannelHarness.Id(
            await ScimChannelHarness.CreateAsync(
                host,
                scim,
                Emails("""[{"type":"work","value":"a@w.example","display":"Desk"}]"""),
                cancellationToken,
                ScimEqualValueResource.Type));

        // Act
        await ScimChannelHarness.ReplaceAsync(
            host,
            File(fields, ScimEqualValueResource.Type),
            id,
            Emails("""[{"type":"work","value":"a@w.example","display":"DESK","primary":true}]"""),
            cancellationToken,
            ScimEqualValueResource.Type);

        // Assert
        var email = (await ScimChannelHarness.GetAsync(host, scim, id, cancellationToken, ScimEqualValueResource.Type))
            .Resource
            .GetProperty("emails")[0];

        Assert.True(
            email
                .GetProperty("primary")
                .GetBoolean());

        Assert.Equal(
            "Desk",
            email
                .GetProperty("display")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_LowerRankSendsItsTypeValueInAnotherCaseAndOrder_KeepsTheStoredElements(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = new ScimTestChannelFields(types: [ScimEqualValueResource.Type, ScimIdentityResourceTypes.Group])
            .With("scim", ["*"], ("emails", 2))
            .With("file", ["*"], ("emails", 1));

        var scim = ScimChannelHarness.Scope(fields, "scim");
        var id = ScimChannelHarness.Id(
            await ScimChannelHarness.CreateAsync(
                host,
                scim,
                Emails("""[{"type":"Branch","value":"a@w.example"},{"type":"home","value":"b@h.example"}]"""),
                cancellationToken,
                ScimEqualValueResource.Type));

        // Act
        await ScimChannelHarness.ReplaceAsync(
            host,
            File(fields, ScimEqualValueResource.Type),
            id,
            Emails(
                """
                [{"type":"home","value":"B@h.example"},{"type":"mobile","value":"c@m.example"},
                {"type":"BRANCH","value":"A@w.example"}]
                """),
            cancellationToken,
            ScimEqualValueResource.Type);

        // Assert
        var read = await ScimChannelHarness.GetAsync(host, scim, id, cancellationToken, ScimEqualValueResource.Type);
        Assert.Equal(["a@w.example", "c@m.example", "b@h.example"], EmailValues(read));
    }

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task ReplaceAsync_ReadOnlyMembersSentByValueInAnotherOrder_KeepsTheStoredMembers(
        int databaseLevel,
        int efLevel,
        bool wholeList
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = wholeList
            ? Granted("displayName")
            : Granted("displayName", "members[type eq \"Group\"]");

        var scim = ScimChannelHarness.Scope(fields, "scim");
        var first = ScimChannelHarness.Id(
            await ScimChannelHarness.CreateAsync(host, scim, Named("first"), cancellationToken));

        var second = ScimChannelHarness.Id(
            await ScimChannelHarness.CreateAsync(host, scim, Named("second"), cancellationToken));

        var group = ScimIdentityResourceTypes.Group;
        var created = await ScimChannelHarness.CreateAsync(
            host,
            scim,
            Team("Team", first, second),
            cancellationToken,
            group);

        var id = ScimChannelHarness.Id(created);
        var before = await ScimChannelHarness.GetAsync(host, scim, id, cancellationToken, group);

        // Act
        await ScimChannelHarness.ReplaceAsync(
            host,
            File(fields, group),
            id,
            Team("Renamed", second, first),
            cancellationToken,
            group);

        // Assert
        var after = await ScimChannelHarness.GetAsync(host, scim, id, cancellationToken, group);
        Assert.Equal("Renamed", ScimChannelHarness.Text(after, "displayName"));
        Assert.Equal(
            before
                .Resource
                .GetProperty("members")
                .GetRawText(),
            after
                .Resource
                .GetProperty("members")
                .GetRawText());
    }

    /// <summary>Starts a full channel and a channel that reads everything and writes the given fields only.</summary>
    private static ScimTestChannelFields Granted(
        params string[] writes
    ) => new ScimTestChannelFields(types: [ScimEqualValueResource.Type, ScimIdentityResourceTypes.Group])
        .With("scim", ["*"])
        .WithGrants("file", ["*"], writes);

    /// <summary>Scopes a write to the field table of the restricted channel, as its access does.</summary>
    private static ScimProvisioningScope File(
        ScimTestChannelFields fields,
        ScimResourceTypeDefinition type
    )
    {
        var policy = ScimTestChannelFields
                .ServicesOf(fields.Fields)
                .GetRequiredService<ScimChannelRegistry>()
                .Channels
                .Single(entry => entry.Channel.Id == "file")
                .Policy
                .For(type)
            ?? throw new InvalidOperationException("The channel has no grant for the type.");

        return ScimChannelHarness
            .Scope(fields, "file")
            .WithWritePolicy(policy.CanWriteValue);
    }

    private static string Emails(
        string emails
    ) => $$"""
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice","emails":{{emails}}}
        """;

    private static string[] EmailValues(
        ScimResourceSnapshot snapshot
    ) => snapshot
        .Resource
        .GetProperty("emails")
        .EnumerateArray()
        .Select(email => email
                .GetProperty("value")
                .GetString()
            ?? string.Empty)

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static string Named(
        string name
    ) => $$"""{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"{{name}}"}""";

    private static string Team(
        string name,
        string first,
        string second
    ) => $$"""
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"{{name}}",
        "members":[{"value":"{{first}}"},{"value":"{{second}}"}]}
        """;
}
