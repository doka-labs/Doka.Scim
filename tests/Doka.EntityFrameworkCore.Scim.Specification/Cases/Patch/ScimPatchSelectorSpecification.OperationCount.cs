namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimPatchSelectorSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task Patch_OneHundredDependentOperations_CommitsThemAsOneChange(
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
        var (status, body) = await site.PatchAsync(
            DependentOperations(ScimPatchSelectorValues.Operation("replace", "displayName", "\"Final\"")),
            cancellationToken);

        var after = await site.ReadAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("""["t98"]""", Attribute(body, "tags"));
        Assert.Equal(
            "Final",
            body
                .GetProperty("displayName")
                .GetString());

        Assert.Equal(before.Journal + 1, after.Journal);
        Assert.Equal(before.Outbox + 1, after.Outbox);
    }

    [Theory]
    [DatabaseLines]
    public async Task Patch_LastOfOneHundredOperationsHasNoTarget_KeepsResourceJournalAndDelivery(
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
        var (status, body) = await site.PatchAsync(
            DependentOperations(
                ScimPatchSelectorValues.Operation(
                    "replace",
                    ScimPatchSelectorValues.Ext + "tags[value eq \"t0\"]",
                    "\"late\"")),
            cancellationToken);

        var after = await site.ReadAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(
            "noTarget",
            body
                .GetProperty("scimType")
                .GetString());

        Assert.Equal(before, after);
    }

    [Theory]
    [DatabaseLines]
    public async Task Patch_MappingRefusesTheResultOfOneHundredOperations_RollsBackResourceJournalAndDelivery(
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
            DependentOperations(ScimPatchSelectorValues.Operation("replace", "displayName", "\"Vetoed\"")),
            cancellationToken);

        var after = await site.ReadAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal(before, after);
    }

    /// <summary>Builds 99 operations that each select the value of the one before, and the given last one.</summary>
    private static string DependentOperations(
        string last
    ) => ScimPatchSelectorValues.Patch(
    [
        ScimPatchSelectorValues.Operation("replace", ScimPatchSelectorValues.Ext + "tags", """["t0"]"""),
        .. Enumerable
            .Range(1, 98)
            .Select(index => ScimPatchSelectorValues.Operation(
                "replace",
                FormattableString.Invariant($"{ScimPatchSelectorValues.Ext}tags[value eq \"t{index - 1}\"]"),
                FormattableString.Invariant($"\"t{index}\""))),
        last,
    ]);
}
