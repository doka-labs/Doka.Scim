namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimPatchSelectorSpecification<TServer>
{
    private const string EmptyTags = """["","a",""," "]""";
    private const string EmptyCodes = """["","A"]""";
    private const string Blank = """{"kind":"","code":"c","note":""}""";
    private const string BlankNote = """{"kind":"k","note":""}""";
    private const string NoNote = """{"kind":"k2"}""";
    private const string BlankType = """{"value":"a@example.com","type":""}""";
    private const string NoType = """{"value":"b@example.com"}""";
    private const string Renoted = """[{"kind":"","code":"c","note":"n"},{"kind":"k","note":"n"},""" + NoNote + "]";
    private const string AllBlankNotes = "[" + Blank + "," + BlankNote + """,{"kind":"k2","note":""}]""";

    // WHY: An engine that stores an empty string as NULL, or pads or trims text, would turn these values into
    // unassigned or equal ones; every engine has to return them as written.
    private const string StoredEmpties = $$$"""
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User","{{{Marks}}}"],"userName":"selector-subject",
         "emails":[{{{BlankType}}},{{{NoType}}}],
         "{{{Marks}}}":{"tags":{{{EmptyTags}}},"codes":{{{EmptyCodes}}},
           "entries":[{{{Blank}}},{{{BlankNote}}},{{{NoNote}}}]}}
        """;

    [Theory]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "tags[value eq \"\"]", "tags", """["a"," "]""")]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "tags[value ne \"\"]", "tags", """["",""]""")]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "tags[value pr]", "tags", """["",""]""")]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "tags[not (value pr)]", "tags", """["a"," "]""")]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "tags[value ne null]", "tags", null)]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "tags[value eq \" \"]", "tags", """["","a",""]""")]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "codes[value eq \"\"]", "codes", """["A"]""")]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "codes[value pr]", "codes", """[""]""")]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "entries[note eq \"\"]", "entries", "[" + NoNote + "]")]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "entries[note ne null]", "entries", "[" + NoNote + "]")]
    [DatabaseLines(
        ScimPatchSelectorValues.Ext + "entries[note eq null]",
        "entries",
        "[" + Blank + "," + BlankNote + "]")]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "entries[not (note pr)]", "entries", null)]
    [DatabaseLines(
        ScimPatchSelectorValues.Ext + "entries[kind eq \"\"]",
        "entries",
        "[" + BlankNote + "," + NoNote + "]")]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "entries[kind pr]", "entries", "[" + Blank + "]")]
    [DatabaseLines("emails[type eq \"\"]", "emails", "[" + NoType + "]")]
    [DatabaseLines("emails[type eq null]", "emails", "[" + BlankType + "]")]
    public async Task PatchAsync_RemovalAmongStoredEmptyStrings_SelectsThemApartFromUnassignedAndPresentValues(
        int databaseLevel,
        int efLevel,
        string path,
        string attribute,
        string? expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var site = await Site.StartAsync(database, cancellationToken, StoredEmpties);
        var before = await site.ReadAsync(cancellationToken);

        // Act
        var (status, answer) = await site.PatchAsync(
            ScimPatchSelectorValues.Patch(ScimPatchSelectorValues.Operation("remove", path, null)),
            cancellationToken);

        // Assert
        var after = await site.ReadAsync(cancellationToken);
        using var stored = JsonDocument.Parse(after.Body);
        Assert.Equal(HttpStatusCode.OK, status);
        AssertSame(expected, Attribute(answer, attribute));
        AssertSame(expected, Attribute(stored.RootElement, attribute));
        AssertOneWrite(before, after);
    }

    [Theory]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "tags[value eq null]")]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "codes[value eq null]")]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "codes[value eq \" \"]")]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "entries[note pr]")]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "entries[note ne \"\"]")]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "entries[note eq \" \"]")]
    [DatabaseLines("emails[type pr]")]
    [DatabaseLines("emails[type ne \"\"]")]
    public async Task PatchAsync_RemovalMatchingNoStoredEmptyString_ReturnsThemAsWrittenAndStoresNothing(
        int databaseLevel,
        int efLevel,
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var site = await Site.StartAsync(database, cancellationToken, StoredEmpties);
        var before = await site.ReadAsync(cancellationToken);

        // Act
        var (status, answer) = await site.PatchAsync(
            ScimPatchSelectorValues.Patch(ScimPatchSelectorValues.Operation("remove", path, null)),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        AssertSame(EmptyTags, Attribute(answer, "tags"));
        AssertSame(EmptyCodes, Attribute(answer, "codes"));
        AssertSame("[" + Blank + "," + BlankNote + "," + NoNote + "]", Attribute(answer, "entries"));
        AssertSame("[" + BlankType + "," + NoType + "]", Attribute(answer, "emails"));
        Assert.Equal(before, await site.ReadAsync(cancellationToken));
    }

    [Theory]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "tags[value eq \"a\"]", "\"\"", "tags", """["","",""," "]""")]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "tags[value eq \"\"]", "\"b\"", "tags", """["b","a","b"," "]""")]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "entries[note eq \"\"].note", "\"n\"", "entries", Renoted)]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "entries[kind eq \"k2\"].note", "\"\"", "entries", AllBlankNotes)]
    public async Task PatchAsync_ReplacementOfSelectedElements_AssignsAndOverwritesOnlyTheirEmptyStrings(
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
        await using var site = await Site.StartAsync(database, cancellationToken, StoredEmpties);
        var before = await site.ReadAsync(cancellationToken);

        // Act
        var (status, _) = await site.PatchAsync(
            ScimPatchSelectorValues.Patch(ScimPatchSelectorValues.Operation("replace", path, value)),
            cancellationToken);

        // Assert
        var after = await site.ReadAsync(cancellationToken);
        using var stored = JsonDocument.Parse(after.Body);
        Assert.Equal(HttpStatusCode.OK, status);
        AssertSame(expected, Attribute(stored.RootElement, attribute));
        AssertOneWrite(before, after);
    }

    [Theory]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "tags[value ge null]")]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "tags[value co null]")]
    public async Task PatchAsync_OrderingOrSubstringComparisonWithNull_IsRejectedAsInvalidFilter(
        int databaseLevel,
        int efLevel,
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var site = await Site.StartAsync(database, cancellationToken, StoredEmpties);
        var before = await site.ReadAsync(cancellationToken);

        // Act
        var (status, error) = await site.PatchAsync(
            ScimPatchSelectorValues.Patch(ScimPatchSelectorValues.Operation("remove", path, null)),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, status);
        AssertError(error, 400, "invalidFilter", BindingDetail);
        Assert.Equal(before, await site.ReadAsync(cancellationToken));
    }
}
