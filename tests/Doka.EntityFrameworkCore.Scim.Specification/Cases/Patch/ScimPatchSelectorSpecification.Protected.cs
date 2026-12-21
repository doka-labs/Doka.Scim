namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimPatchSelectorSpecification<TServer>
{
    private const string Vaults = ScimPatchSelectorValues.Ext + "vaults";
    private const string Renamed = """[{"name":"one"},{"name":"x"},{"name":"three"}]""";

    private const string StoredVaults = $$$"""
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User","{{{Marks}}}"],"userName":"selector-subject",
         "{{{Marks}}}":{"vaults":[{"name":"one","pin":"1111"},{"name":"two","pin":"2222"},{"name":"three"}]}}
        """;

    [Theory]
    [DatabaseLines("replace", Vaults + "[pin eq \"2222\"].name", "\"x\"", Renamed)]
    [DatabaseLines("remove", Vaults + "[pin eq \"1111\"]", null, """[{"name":"two"},{"name":"three"}]""")]
    [DatabaseLines("remove", Vaults + "[pin pr]", null, """[{"name":"three"}]""")]
    [DatabaseLines("remove", Vaults + "[not (pin pr)]", null, """[{"name":"one"},{"name":"two"}]""")]
    public async Task PatchAsync_SelectorOnANeverReturnedFieldTheHostLetsCompare_ChangesExactlyTheMatchingRecords(
        int databaseLevel,
        int efLevel,
        string action,
        string path,
        string? value,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var site = await Site.StartAsync(database, cancellationToken, StoredVaults);
        var before = await site.ReadAsync(cancellationToken);
        site.Access.ComparesPins = true;

        // Act
        var (status, answer) = await site.PatchAsync(
            ScimPatchSelectorValues.Patch(ScimPatchSelectorValues.Operation(action, path, value)),
            cancellationToken);

        // Assert
        var after = await site.ReadAsync(cancellationToken);
        using var stored = JsonDocument.Parse(after.Body);
        Assert.Equal(HttpStatusCode.OK, status);
        AssertSame(expected, Attribute(answer, "vaults"));
        AssertSame(expected, Attribute(stored.RootElement, "vaults"));
        Assert.DoesNotContain("pin", answer.GetRawText(), StringComparison.Ordinal);
        AssertOneWrite(before, after);
    }

    [Theory]
    [DatabaseLines("replace", Vaults + "[pin eq \"2222\"].name", "\"x\"")]
    [DatabaseLines("replace", Vaults + "[pin eq \"9999\"].name", "\"x\"")]
    [DatabaseLines("remove", Vaults + "[pin eq \"1111\"]", null)]
    [DatabaseLines("remove", Vaults + "[pin eq \"9999\"]", null)]
    [DatabaseLines("remove", Vaults + "[pin pr]", null)]
    [DatabaseLines("remove", Vaults + "[name eq \"one\" and pin pr]", null)]
    public async Task PatchAsync_SelectorOnANeverReturnedFieldWithoutLeave_IsDeniedAlikeForMatchingAndEmptySelections(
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
        await using var site = await Site.StartAsync(database, cancellationToken, StoredVaults);
        var before = await site.ReadAsync(cancellationToken);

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
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task PatchAsync_SelectorOnTheReturnedSiblingOfANeverReturnedField_NeedsNoLeaveOfTheHost(
        int databaseLevel,
        int efLevel,
        bool comparesPins
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var site = await Site.StartAsync(database, cancellationToken, StoredVaults);
        var before = await site.ReadAsync(cancellationToken);
        site.Access.ComparesPins = comparesPins;

        // Act
        var (status, _) = await site.PatchAsync(
            ScimPatchSelectorValues.Patch(
                ScimPatchSelectorValues.Operation("remove", Vaults + "[name eq \"one\"]", null)),
            cancellationToken);

        // Assert
        var after = await site.ReadAsync(cancellationToken);
        using var stored = JsonDocument.Parse(after.Body);
        Assert.Equal(HttpStatusCode.OK, status);
        AssertSame("""[{"name":"two"},{"name":"three"}]""", Attribute(stored.RootElement, "vaults"));
        AssertOneWrite(before, after);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_AssignmentOnANeverReturnedFieldSelectingNoRecord_IsRejectedAsNoTarget(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var site = await Site.StartAsync(database, cancellationToken, StoredVaults);
        var before = await site.ReadAsync(cancellationToken);
        site.Access.ComparesPins = true;

        // Act
        var (status, error) = await site.PatchAsync(
            ScimPatchSelectorValues.Patch(
                ScimPatchSelectorValues.Operation("replace", Vaults + "[pin eq \"9999\"].name", "\"x\"")),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, status);
        AssertError(error, 400, "noTarget", NoTargetDetail);
        Assert.Equal(before, await site.ReadAsync(cancellationToken));
    }
}
