namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Sends PATCH operations with element selectors through the mounted endpoints against one stored subject. Every
/// engine has to select the same elements from the values it stored: text compared by the declared case rule only,
/// never by a column collation, and unassigned values told apart from empty and present ones.
/// </summary>
public abstract partial class ScimPatchSelectorSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const string Marks = ScimPatchSelectorValues.Marks;
    private const string AllTags = """["Red","blue","red","red ","cafe","caf\u00e9"]""";
    private const string AllCodes = """["Ab","ab","AB"]""";
    private const string First = """{"kind":"Alpha","code":"Xy","note":"first"}""";
    private const string Second = """{"kind":"alpha","code":"xy"}""";
    private const string Third = """{"kind":"beta","code":"XY","note":"last"}""";
    private const string Noted = """{"kind":"alpha","code":"xy","note":"n"}""";
    private const string Work = """{"value":"a@example.com","type":"work"}""";
    private const string Home = """{"value":"b@example.com","type":"home"}""";
    private const string Untyped = """{"value":"c@example.com"}""";
    private const string BothNoted = """[{"kind":"Alpha","code":"Xy","note":"n"},""" + Noted + "," + Third + "]";
    private const string SecondNoted = "[" + First + "," + Noted + "," + Third + "]";
    private const string Rehomed = "[" + Work + """,{"value":"n@example.com","type":"home"},""" + Untyped + "]";

    protected ScimPatchSelectorSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines(
        "replace",
        "tags[value eq \"RED\"]",
        "\"x\"",
        "tags",
        """["x","blue","x","red ","cafe","caf\u00e9"]""")]
    [DatabaseLines(
        "add",
        "tags[value eq \"blue\"]",
        "\"x\"",
        "tags",
        """["Red","x","red","red ","cafe","caf\u00e9"]""")]
    [DatabaseLines("remove", "tags[value eq \"cafe\"]", null, "tags", """["Red","blue","red","red ","caf\u00e9"]""")]
    [DatabaseLines("remove", "tags[value eq \"caf\u00e9\"]", null, "tags", """["Red","blue","red","red ","cafe"]""")]
    [DatabaseLines("remove", "tags[value eq \"red \"]", null, "tags", """["Red","blue","red","cafe","caf\u00e9"]""")]
    [DatabaseLines(
        "remove",
        "tags[value eq \"red\" or value eq \"blue\"]",
        null,
        "tags",
        """["red ","cafe","caf\u00e9"]""")]
    [DatabaseLines("remove", "tags[not (value eq \"red\")]", null, "tags", """["Red","red"]""")]
    [DatabaseLines("remove", "tags[value sw \"RED\"]", null, "tags", """["blue","cafe","caf\u00e9"]""")]
    [DatabaseLines("remove", "tags[value pr]", null, "tags", null)]
    [DatabaseLines("replace", "codes[value eq \"ab\"]", "\"x\"", "codes", """["Ab","x","AB"]""")]
    [DatabaseLines("remove", "codes[value eq \"AB\"]", null, "codes", """["Ab","ab"]""")]
    [DatabaseLines("remove", "codes[value sw \"A\"]", null, "codes", """["ab"]""")]
    public async Task PatchAsync_SimpleListSelector_ChangesExactlyTheMatchingValuesAsOneWrite(
        int databaseLevel,
        int efLevel,
        string action,
        string path,
        string? value,
        string attribute,
        string? expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var site = await Site.StartAsync(database, cancellationToken);
        var before = await site.ReadAsync(cancellationToken);

        // Act
        var (status, answer) = await site.PatchAsync(
            ScimPatchSelectorValues.Patch(
                ScimPatchSelectorValues.Operation(action, ScimPatchSelectorValues.Ext + path, value)),
            cancellationToken);

        // Assert
        var after = await site.ReadAsync(cancellationToken);
        Assert.Equal(HttpStatusCode.OK, status);
        AssertSelected(attribute, expected, answer, after);
        AssertOneWrite(before, after);
    }

    [Theory]
    [DatabaseLines(
        "replace",
        ScimPatchSelectorValues.Ext + "entries[kind eq \"ALPHA\"].note",
        "\"n\"",
        "entries",
        BothNoted)]
    [DatabaseLines(
        "replace",
        ScimPatchSelectorValues.Ext + "entries[code eq \"xy\"].note",
        "\"n\"",
        "entries",
        SecondNoted)]
    [DatabaseLines(
        "remove",
        ScimPatchSelectorValues.Ext + "entries[kind eq \"alpha\" and code eq \"Xy\"]",
        null,
        "entries",
        "[" + Second + "," + Third + "]")]
    [DatabaseLines(
        "remove",
        ScimPatchSelectorValues.Ext + "entries[kind eq \"alpha\" or code eq \"XY\"]",
        null,
        "entries",
        null)]
    [DatabaseLines("remove", ScimPatchSelectorValues.Ext + "entries[note pr]", null, "entries", "[" + Second + "]")]
    [DatabaseLines(
        "remove",
        ScimPatchSelectorValues.Ext + "entries[not (note pr)]",
        null,
        "entries",
        "[" + First + "," + Third + "]")]
    [DatabaseLines(
        "remove",
        ScimPatchSelectorValues.Ext + "entries[note eq null]",
        null,
        "entries",
        "[" + First + "," + Third + "]")]
    [DatabaseLines(
        "remove",
        ScimPatchSelectorValues.Ext + "entries[code co \"y\"]",
        null,
        "entries",
        "[" + Third + "]")]
    [DatabaseLines("replace", "emails[type eq \"home\"].value", "\"n@example.com\"", "emails", Rehomed)]
    [DatabaseLines("remove", "emails[type eq \"WORK\"]", null, "emails", "[" + Home + "," + Untyped + "]")]
    [DatabaseLines("remove", "emails[not (type pr)]", null, "emails", "[" + Work + "," + Home + "]")]
    [DatabaseLines("remove", "emails[type eq null]", null, "emails", "[" + Work + "," + Home + "]")]
    public async Task PatchAsync_ComplexListSelector_ChangesExactlyTheMatchingElementsAsOneWrite(
        int databaseLevel,
        int efLevel,
        string action,
        string path,
        string? value,
        string attribute,
        string? expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var site = await Site.StartAsync(database, cancellationToken);
        var before = await site.ReadAsync(cancellationToken);

        // Act
        var (status, answer) = await site.PatchAsync(
            ScimPatchSelectorValues.Patch(ScimPatchSelectorValues.Operation(action, path, value)),
            cancellationToken);

        // Assert
        var after = await site.ReadAsync(cancellationToken);
        Assert.Equal(HttpStatusCode.OK, status);
        AssertSelected(attribute, expected, answer, after);
        AssertOneWrite(before, after);
    }

    [Theory]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "tags[value eq \"none\"]")]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "tags[value eq \"re\"]")]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "tags[value eq \"red  \"]")]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "tags[value eq \"caf\u00e8\"]")]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "tags[value eq \"\"]")]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "tags[value eq null]")]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "tags[not (value pr)]")]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "codes[value eq \"aB\"]")]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "codes[value sw \"a\" and value ew \"B\"]")]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "entries[code eq \"xY\"]")]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "entries[kind eq \"alpha\" and code eq \"XY\"]")]
    [DatabaseLines(ScimPatchSelectorValues.Ext + "entries[note eq \"\"]")]
    [DatabaseLines("emails[type eq \"other\"]")]
    [DatabaseLines("emails[type eq \"\"]")]
    public async Task PatchAsync_RemovalSelectingNoElement_SucceedsAndStoresNothing(
        int databaseLevel,
        int efLevel,
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var site = await Site.StartAsync(database, cancellationToken);
        var before = await site.ReadAsync(cancellationToken);

        // Act
        var (status, answer) = await site.PatchAsync(
            ScimPatchSelectorValues.Patch(ScimPatchSelectorValues.Operation("remove", path, null)),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        AssertSame(AllTags, Attribute(answer, "tags"));
        AssertSame(AllCodes, Attribute(answer, "codes"));
        AssertSame("[" + First + "," + Second + "," + Third + "]", Attribute(answer, "entries"));
        AssertSame("[" + Work + "," + Home + "," + Untyped + "]", Attribute(answer, "emails"));
        Assert.Equal(before, await site.ReadAsync(cancellationToken));
    }

    [Theory]
    [DatabaseLines("replace", ScimPatchSelectorValues.Ext + "tags[value eq \"none\"]", "\"x\"")]
    [DatabaseLines("add", ScimPatchSelectorValues.Ext + "tags[value eq \"none\"]", "\"x\"")]
    [DatabaseLines("replace", ScimPatchSelectorValues.Ext + "tags[value eq \"caf\u00e8\"]", "\"x\"")]
    [DatabaseLines("replace", ScimPatchSelectorValues.Ext + "tags[value eq \"red  \"]", "\"x\"")]
    [DatabaseLines("replace", ScimPatchSelectorValues.Ext + "tags[value eq null]", "\"x\"")]
    [DatabaseLines("replace", ScimPatchSelectorValues.Ext + "codes[value eq \"aB\"]", "\"x\"")]
    [DatabaseLines("replace", ScimPatchSelectorValues.Ext + "entries[code eq \"xY\"].note", "\"x\"")]
    [DatabaseLines("replace", ScimPatchSelectorValues.Ext + "entries[note eq \"\"].note", "\"x\"")]
    [DatabaseLines("replace", "emails[type eq \"other\"].value", "\"x@example.com\"")]
    public async Task PatchAsync_AssignmentSelectingNoElement_IsRejectedAsNoTargetWithoutEffect(
        int databaseLevel,
        int efLevel,
        string action,
        string path,
        string value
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
        AssertError(error, 400, "noTarget", NoTargetDetail);
        Assert.Equal(before, await site.ReadAsync(cancellationToken));
    }

    private static void AssertSame(
        string? expected,
        string? actual
    ) => Assert.True(SameJson(expected, actual), expected + " <> " + actual);

    /// <summary>Compares two JSON texts by value; two missing texts are the same, one missing text is not.</summary>
    private static bool SameJson(
        string? expected,
        string? actual
    )
    {
        if (expected is null
            || actual is null)
        {
            return expected == actual;
        }

        using var left = JsonDocument.Parse(expected);
        using var right = JsonDocument.Parse(actual);

        return JsonElement.DeepEquals(left.RootElement, right.RootElement);
    }

    private static void AssertSelected(
        string attribute,
        string? expected,
        JsonElement answer,
        Evidence after
    )
    {
        using var stored = JsonDocument.Parse(after.Body);
        AssertSame(expected, Attribute(answer, attribute));
        AssertSame(expected, Attribute(stored.RootElement, attribute));
        foreach (var (other, untouched) in new[]
            {
                ("tags", AllTags),
                ("codes", AllCodes),
                ("entries", "[" + First + "," + Second + "," + Third + "]"),
                ("emails", "[" + Work + "," + Home + "," + Untyped + "]"),
            })
        {
            if (other != attribute)
            {
                AssertSame(untouched, Attribute(stored.RootElement, other));
            }
        }
    }

    private static void AssertOneWrite(
        Evidence before,
        Evidence after
    )
    {
        Assert.NotNull(before.Version);
        Assert.NotNull(after.Version);
        Assert.NotEqual(before.Version, after.Version);
        Assert.Equal((before.Journal + 1, before.Outbox + 1), (after.Journal, after.Outbox));
    }
}
