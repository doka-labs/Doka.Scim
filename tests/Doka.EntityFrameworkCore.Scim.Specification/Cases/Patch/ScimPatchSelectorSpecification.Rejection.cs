namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimPatchSelectorSpecification<TServer>
{
    private const string PathDetail = "The PATCH path is invalid for this resource type.";
    private const string SelectorDetail = "The PATCH selector is invalid.";
    private const string BindingDetail = "The selector is incompatible with its element schema.";
    private const string AssignmentDetail = "The operation contains an invalid or ambiguous assignment.";
    private const string SchemaDetail = "The resource does not satisfy its schema.";
    private const string NoTargetDetail = "No current value matches the PATCH selector.";
    private const string DeniedDetail = "Attribute access denied.";
    private const string VetoDetail = "The marks application rejects this display name.";

    private const string Retag = """{"op":"replace","path":"urn:example:marks:tags[value eq \"red\"]","value":"x"}""";
    private const string Rename = """{"op":"replace","path":"displayName","value":"Renamed"}""";

    private const string Annotate =
        """{"op":"replace","path":"urn:example:marks:entries[kind eq \"alpha\"].note","value":"n"}""";

    [Theory]
    [DatabaseLines("remove", ScimPatchSelectorValues.Ext + "unknown[value eq \"a\"]", null, "invalidPath", PathDetail)]
    [DatabaseLines("remove", "displayName[value eq \"a\"]", null, "invalidPath", PathDetail)]
    [DatabaseLines(
        "remove",
        ScimPatchSelectorValues.Ext + "tags[value eq \"red\"].value",
        null,
        "invalidPath",
        PathDetail)]
    [DatabaseLines(
        "remove",
        ScimPatchSelectorValues.Ext + "entries[kind eq \"alpha\"].unknown",
        null,
        "invalidPath",
        PathDetail)]
    [DatabaseLines("remove", ScimPatchSelectorValues.Ext + "tags[value eq \"red\"", null, "invalidPath", PathDetail)]
    [DatabaseLines("remove", ScimPatchSelectorValues.Ext + "tags[]", null, "invalidFilter", SelectorDetail)]
    [DatabaseLines(
        "remove",
        ScimPatchSelectorValues.Ext + "tags[value xx \"red\"]",
        null,
        "invalidFilter",
        SelectorDetail)]
    [DatabaseLines(
        "remove",
        ScimPatchSelectorValues.Ext + "tags[kind eq \"red\"]",
        null,
        "invalidFilter",
        BindingDetail)]
    [DatabaseLines("remove", ScimPatchSelectorValues.Ext + "tags[value eq 3]", null, "invalidFilter", BindingDetail)]
    [DatabaseLines(
        "remove",
        ScimPatchSelectorValues.Ext + "entries[unknown eq \"alpha\"]",
        null,
        "invalidFilter",
        BindingDetail)]
    [DatabaseLines("remove", ScimPatchSelectorValues.Ext + "entries[kind gt 3]", null, "invalidFilter", BindingDetail)]
    [DatabaseLines(
        "replace",
        ScimPatchSelectorValues.Ext + "tags[value eq \"red\"]",
        "[\"b\"]",
        "invalidValue",
        AssignmentDetail)]
    [DatabaseLines(
        "replace",
        ScimPatchSelectorValues.Ext + "tags[value eq \"red\"]",
        "3",
        "invalidValue",
        AssignmentDetail)]
    [DatabaseLines(
        "replace",
        ScimPatchSelectorValues.Ext + "tags[value eq \"red\"]",
        null,
        "invalidValue",
        AssignmentDetail)]
    [DatabaseLines(
        "replace",
        ScimPatchSelectorValues.Ext + "entries[kind eq \"alpha\"].note",
        "3",
        "invalidValue",
        SchemaDetail)]
    public async Task PatchAsync_UnfitSelectorOperation_IsRejectedWithItsOwnErrorTypeAndWithoutEffect(
        int databaseLevel,
        int efLevel,
        string action,
        string path,
        string? value,
        string scimType,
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
            ScimPatchSelectorValues.Patch(ScimPatchSelectorValues.Operation(action, path, value)),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, status);
        AssertError(error, 400, scimType, detail);
        Assert.Equal(before, await site.ReadAsync(cancellationToken));
    }

    [Theory]
    [DatabaseLines("remove", ScimPatchSelectorValues.Ext + "entries[note eq \"first\"]", null)]
    [DatabaseLines("remove", ScimPatchSelectorValues.Ext + "entries[note eq \"absent\"]", null)]
    [DatabaseLines("remove", ScimPatchSelectorValues.Ext + "entries[kind eq \"alpha\" and note pr]", null)]
    [DatabaseLines("replace", ScimPatchSelectorValues.Ext + "entries[not (note eq \"absent\")].kind", "\"x\"")]
    public async Task PatchAsync_SelectorComparingAnUnreadableField_IsDeniedAlikeForMatchingAndEmptySelections(
        int databaseLevel,
        int efLevel,
        string action,
        string path,
        string? value
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var site = await Site.StartAsync(database, cancellationToken);
        var before = await site.ReadAsync(cancellationToken);
        site.Access.DeniedReadField = "entries.note";

        // Act
        var (status, error) = await site.PatchAsync(
            ScimPatchSelectorValues.Patch(ScimPatchSelectorValues.Operation(action, path, value)),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, status);
        AssertError(error, 403, null, DeniedDetail);
        Assert.Equal(before, await site.ReadAsync(cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_SelectorComparingOnlyReadableFields_AppliesBesideAnUnreadableSibling(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var site = await Site.StartAsync(database, cancellationToken);
        var before = await site.ReadAsync(cancellationToken);
        site.Access.DeniedReadField = "entries.note";

        // Act
        var (status, _) = await site.PatchAsync(
            ScimPatchSelectorValues.Patch(
                ScimPatchSelectorValues.Operation(
                    "remove",
                    ScimPatchSelectorValues.Ext + "entries[kind eq \"alpha\"]",
                    null)),
            cancellationToken);

        // Assert
        var after = await site.ReadAsync(cancellationToken);
        using var stored = JsonDocument.Parse(after.Body);
        Assert.Equal(HttpStatusCode.OK, status);
        AssertSame("[" + Third + "]", Attribute(stored.RootElement, "entries"));
        AssertOneWrite(before, after);
    }

    [Theory]
    [DatabaseLines(
        "replace",
        ScimPatchSelectorValues.Ext + "tags[value eq \"red\"]",
        "\"y\"",
        400,
        "noTarget",
        NoTargetDetail)]
    [DatabaseLines(
        "replace",
        ScimPatchSelectorValues.Ext + "entries[note eq \"first\"].kind",
        "\"y\"",
        400,
        "noTarget",
        NoTargetDetail)]
    [DatabaseLines(
        "replace",
        ScimPatchSelectorValues.Ext + "entries[kind eq \"beta\"].note",
        "3",
        400,
        "invalidValue",
        SchemaDetail)]
    [DatabaseLines(
        "replace",
        ScimPatchSelectorValues.Ext + "tags[value eq \"x\"]",
        "[\"y\"]",
        400,
        "invalidValue",
        AssignmentDetail)]
    [DatabaseLines(
        "remove",
        ScimPatchSelectorValues.Ext + "tags[kind eq \"x\"]",
        null,
        400,
        "invalidFilter",
        BindingDetail)]
    [DatabaseLines(
        "remove",
        ScimPatchSelectorValues.Ext + "unknown[value eq \"x\"]",
        null,
        400,
        "invalidPath",
        PathDetail)]
    public async Task PatchAsync_LaterFailingOperation_LeavesNoRevisionJournalOrOutboxRowOfTheEarlierOnes(
        int databaseLevel,
        int efLevel,
        string action,
        string path,
        string? value,
        int expectedStatus,
        string scimType,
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
            ScimPatchSelectorValues.Patch(
                Retag,
                Rename,
                Annotate,
                ScimPatchSelectorValues.Operation(action, path, value)),
            cancellationToken);

        // Assert
        Assert.Equal(expectedStatus, (int)status);
        AssertError(error, expectedStatus, scimType, detail);
        Assert.Equal(before, await site.ReadAsync(cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_MappingRejectingTheChange_LeavesNoRevisionJournalOrOutboxRowOfTheSelectorOperations(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var site = await Site.StartAsync(database, cancellationToken);
        var before = await site.ReadAsync(cancellationToken);

        // Act
        var (status, error) = await site.PatchAsync(
            ScimPatchSelectorValues.Patch(
                Retag,
                Annotate,
                ScimPatchSelectorValues.Operation("replace", "displayName", "\"Vetoed\"")),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, status);
        AssertError(error, 409, null, VetoDetail);
        Assert.Equal(before, await site.ReadAsync(cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_SeveralSelectorOperations_SelectFromTheEarlierResultsAndCommitAsOneWrite(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var site = await Site.StartAsync(database, cancellationToken);
        var before = await site.ReadAsync(cancellationToken);

        // Act
        var (status, _) = await site.PatchAsync(
            ScimPatchSelectorValues.Patch(
                Retag,
                Rename,
                Annotate,
                ScimPatchSelectorValues.Operation(
                    "replace",
                    ScimPatchSelectorValues.Ext + "tags[value eq \"x\"]",
                    "\"y\""),
                ScimPatchSelectorValues.Operation(
                    "remove",
                    ScimPatchSelectorValues.Ext + "entries[note eq \"n\" and code eq \"Xy\"]",
                    null)),
            cancellationToken);

        // Assert
        var after = await site.ReadAsync(cancellationToken);
        using var stored = JsonDocument.Parse(after.Body);
        Assert.Equal(HttpStatusCode.OK, status);
        AssertSame("""["y","blue","y","red ","cafe","caf\u00e9"]""", Attribute(stored.RootElement, "tags"));
        AssertSame(
            """[{"kind":"alpha","code":"xy","note":"n"},""" + Third + "]",
            Attribute(stored.RootElement, "entries"));

        Assert.Equal(
            "Renamed",
            stored
                .RootElement
                .GetProperty("displayName")
                .GetString());

        AssertOneWrite(before, after);
    }
}
