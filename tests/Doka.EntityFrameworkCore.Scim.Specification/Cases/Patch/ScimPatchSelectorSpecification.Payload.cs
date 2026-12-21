namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimPatchSelectorSpecification<TServer>
{
    private const string AlphaEntries = ScimPatchSelectorValues.Ext + "entries[kind eq \"alpha\"]";
    private const string Replaced = """[{"kind":"z"},{"kind":"z"},""" + Third + "]";
    private const string Submitted = """[{"kind":"a","bogus":"v"},{"bogus":"v"}]""";

    private const string Subject = $$"""
        "schemas":["urn:ietf:params:scim:schemas:core:2.0:User","{{Marks}}"],"userName":"selector-subject"
        """;

    [Theory]
    [DatabaseLines(AlphaEntries, """{"kind":"z"}""", "entries", Replaced)]
    [DatabaseLines(AlphaEntries, """{"kind":"z","other":"x"}""", "entries", Replaced)]
    [DatabaseLines(AlphaEntries, """{"other":"x"}""", "entries", "[" + Third + "]")]
    [DatabaseLines(AlphaEntries, "{}", "entries", "[" + Third + "]")]
    [DatabaseLines(AlphaEntries, "null", "entries", "[" + Third + "]")]
    [DatabaseLines("emails[type eq \"work\"]", """{"bogus":"x"}""", "emails", "[" + Home + "," + Untyped + "]")]
    [DatabaseLines("emails[type eq \"work\"]", "null", "emails", "[" + Home + "," + Untyped + "]")]
    public async Task PatchAsync_ReplacementOfSelectedRecords_StoresOnlyTheKnownMembersOfItsValue(
        int databaseLevel,
        int efLevel,
        string path,
        string value,
        string attribute,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var site = await Site.StartAsync(database, cancellationToken);
        var before = await site.ReadAsync(cancellationToken);

        // Act
        var (status, answer) = await site.PatchAsync(
            ScimPatchSelectorValues.Patch(ScimPatchSelectorValues.Operation("replace", path, value)),
            cancellationToken);

        // Assert
        var after = await site.ReadAsync(cancellationToken);
        Assert.Equal(HttpStatusCode.OK, status);
        AssertSelected(attribute, expected, answer, after);
        AssertOneWrite(before, after);
    }

    [Theory]
    [DatabaseLines("""{"other":"x"}""")]
    [DatabaseLines("{}")]
    public async Task PatchAsync_AdditionToSelectedRecordsWithoutAKnownMember_SucceedsAndStoresNothing(
        int databaseLevel,
        int efLevel,
        string value
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var site = await Site.StartAsync(database, cancellationToken);
        var before = await site.ReadAsync(cancellationToken);

        // Act
        var (status, answer) = await site.PatchAsync(
            ScimPatchSelectorValues.Patch(ScimPatchSelectorValues.Operation("add", AlphaEntries, value)),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        AssertSame("[" + First + "," + Second + "," + Third + "]", Attribute(answer, "entries"));
        Assert.Equal(before, await site.ReadAsync(cancellationToken));
    }

    [Theory]
    [DatabaseLines(AlphaEntries, "\"text\"", SchemaDetail)]
    [DatabaseLines(AlphaEntries, "3", SchemaDetail)]
    [DatabaseLines(AlphaEntries, "true", SchemaDetail)]
    [DatabaseLines(AlphaEntries, """[{"kind":"z"}]""", SchemaDetail)]
    [DatabaseLines(AlphaEntries, """{"kind":3}""", SchemaDetail)]
    [DatabaseLines(AlphaEntries, """{"kind":"z","note":["n"]}""", SchemaDetail)]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "tags[value eq \"red\"]", "true", AssignmentDetail)]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "tags[value eq \"red\"]", """{"value":"x"}""", AssignmentDetail)]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "tags[value eq \"red\"]", "[]", AssignmentDetail)]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "tags[value eq \"red\"]", """["b","c"]""", AssignmentDetail)]
    public async Task PatchAsync_SelectedReplacementWithAValueOfTheWrongShape_IsRejectedAsInvalidValueWithoutEffect(
        int databaseLevel,
        int efLevel,
        string path,
        string value,
        string detail
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var site = await Site.StartAsync(database, cancellationToken);
        var before = await site.ReadAsync(cancellationToken);

        // Act
        var (status, error) = await site.PatchAsync(
            ScimPatchSelectorValues.Patch(ScimPatchSelectorValues.Operation("replace", path, value)),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, status);
        AssertError(error, 400, "invalidValue", detail);
        Assert.Equal(before, await site.ReadAsync(cancellationToken));
    }

    // WHY: The selector rows above follow the rule every other write of a record list applies; these rows pin that
    // rule itself, so a change to it shows up next to the selector cases.
    [Theory]
    [DatabaseLines("PUT", "{" + Subject + ",\"" + Marks + "\":{\"entries\":" + Submitted + "}}")]
    [DatabaseLines("PATCH", """{"op":"replace","value":{"urn:example:marks":{"entries":""" + Submitted + "}}}")]
    [DatabaseLines("PATCH", """{"op":"replace","path":"urn:example:marks:entries","value":""" + Submitted + "}")]
    public async Task SendAsync_ReplacementOfTheWholeRecordList_StoresOnlyTheKnownMembersOfItsRecords(
        int databaseLevel,
        int efLevel,
        string method,
        string body
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var site = await Site.StartAsync(database, cancellationToken);

        // Act
        var (status, _) = await site.SendAsync(
            new HttpMethod(method),
            method == "PATCH"
                ? ScimPatchSelectorValues.Patch(body)
                : body,
            null,
            cancellationToken);

        // Assert
        using var stored = JsonDocument.Parse((await site.ReadAsync(cancellationToken)).Body);
        Assert.Equal(HttpStatusCode.OK, status);
        AssertSame("""[{"kind":"a"}]""", Attribute(stored.RootElement, "entries"));
    }

    [Theory]
    [DatabaseLines]
    public async Task StartAsync_SubjectWithARecordList_StoresOnlyTheKnownMembersOfItsRecords(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);

        // Act
        await using var site = await Site.StartAsync(
            database,
            cancellationToken,
            "{" + Subject + ",\"" + Marks + "\":{\"entries\":" + Submitted + "}}");

        // Assert
        using var stored = JsonDocument.Parse((await site.ReadAsync(cancellationToken)).Body);
        AssertSame("""[{"kind":"a"}]""", Attribute(stored.RootElement, "entries"));
    }
}
