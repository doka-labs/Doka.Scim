namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTextOrderSpecification<TServer>
{
    [Theory]
    [DatabaseLines(ScimTextOrder.CodePoint, ScimTextOrder.UnicodeCollation)]
    [DatabaseLines(ScimTextOrder.UnicodeCollation, ScimTextOrder.CodePoint)]
    public async Task SearchAsync_HostOfAnotherOrder_Throws503(
        int databaseLevel,
        int efLevel,
        ScimTextOrder stored,
        ScimTextOrder configured
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await ScimTextOrderLab.StartAsync(database, TestCancellationToken);
        await lab
            .Open(stored)
            .CreateLabelAsync("a", TestCancellationToken);

        var other = lab.Open(configured);

        // Act
        var failure = await Record.ExceptionAsync(() => other.FindAsync(Labels(null), TestCancellationToken));

        // Assert
        AssertMismatch(failure);
    }

    [Theory]
    [DatabaseLines(ScimTextOrder.CodePoint, ScimTextOrder.UnicodeCollation)]
    [DatabaseLines(ScimTextOrder.UnicodeCollation, ScimTextOrder.CodePoint)]
    public async Task CreateCycleAsync_HostOfAnotherOrder_Throws503AndStoresNothing(
        int databaseLevel,
        int efLevel,
        ScimTextOrder stored,
        ScimTextOrder configured
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await ScimTextOrderLab.StartAsync(database, TestCancellationToken);
        var owner = lab.Open(stored);
        await owner.CreateLabelAsync("a", TestCancellationToken);
        var other = lab.Open(configured);

        // Act
        var failure = await Record.ExceptionAsync(() => other.CreateLabelAsync("b", TestCancellationToken));

        // Assert
        AssertMismatch(failure);
        Assert.Equal(["a"], await owner.FindAsync(Labels(null), TestCancellationToken));
    }

    [Theory]
    [DatabaseLines(ScimTextOrder.CodePoint, ScimTextOrder.UnicodeCollation)]
    [DatabaseLines(ScimTextOrder.UnicodeCollation, ScimTextOrder.CodePoint)]
    public async Task ReplaceAsync_HostOfAnotherOrder_Throws503(
        int databaseLevel,
        int efLevel,
        ScimTextOrder stored,
        ScimTextOrder configured
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await ScimTextOrderLab.StartAsync(database, TestCancellationToken);
        await lab
            .Open(stored)
            .CreateLabelAsync("a", TestCancellationToken);

        var other = lab.Open(configured);
        var type = ScimTextOrderValues.Label;
        var input = ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { type.BaseSchema.Id },
                    code = "changed",
                }),
            type);

        // Act
        var failure = await Record.ExceptionAsync(() => other.Store.ReplaceAsync(
            ScimTextOrderValues.Scope,
            type,
            "a",
            input,
            null,
            TestCancellationToken));

        // Assert
        AssertMismatch(failure);
    }

    [Theory]
    [DatabaseLines(ScimTextOrder.CodePoint, ScimTextOrder.UnicodeCollation)]
    [DatabaseLines(ScimTextOrder.UnicodeCollation, ScimTextOrder.CodePoint)]
    public async Task DeleteAsync_HostOfAnotherOrder_Throws503AndKeepsTheResource(
        int databaseLevel,
        int efLevel,
        ScimTextOrder stored,
        ScimTextOrder configured
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await ScimTextOrderLab.StartAsync(database, TestCancellationToken);
        var owner = lab.Open(stored);
        await owner.CreateLabelAsync("a", TestCancellationToken);
        var other = lab.Open(configured);

        // Act
        var failure = await Record.ExceptionAsync(() => other.Store.DeleteAsync(
            ScimTextOrderValues.Scope,
            ScimTextOrderValues.Label,
            "a",
            null,
            TestCancellationToken));

        // Assert
        AssertMismatch(failure);
        Assert.Equal(["a"], await owner.FindAsync(Labels(null), TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ActivateAttributeUniquenessAsync_HostOfAnotherOrder_Throws503(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await ScimTextOrderLab.StartAsync(database, TestCancellationToken);
        await lab
            .Open(ScimTextOrder.CodePoint)
            .CreateLabelAsync("a", TestCancellationToken);

        var other = lab.Open(ScimTextOrder.UnicodeCollation);

        // Act
        var failure = await Record.ExceptionAsync(() => other.Store.ActivateAttributeUniquenessAsync(
            ScimTextOrderValues.Scope,
            new ScimResourceCatalog([ScimTextOrderValues.UniqueLabel]),
            ScimTextOrderValues.Label.BaseSchema,
            "link",
            (_, _, _, _) => true,
            TestCancellationToken));

        // Assert
        AssertMismatch(failure);
    }

    [Theory]
    [DatabaseLines(ScimTextOrder.CodePoint)]
    [DatabaseLines(ScimTextOrder.UnicodeCollation)]
    public async Task SearchAsync_EmptyDatabase_ReturnsNothingInEitherOrder(
        int databaseLevel,
        int efLevel,
        ScimTextOrder order
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await ScimTextOrderLab.StartAsync(database, TestCancellationToken);
        var host = lab.Open(order);

        // Act
        var found = await host.FindAsync(Labels(null), TestCancellationToken);

        // Assert
        Assert.Empty(found);
    }

    // WHY: A database written in the target order from the start is the reference for every key a rebuild touches.
    [Theory]
    [DatabaseLines(ScimTextOrder.CodePoint, ScimTextOrder.UnicodeCollation)]
    [DatabaseLines(ScimTextOrder.UnicodeCollation, ScimTextOrder.CodePoint)]
    public async Task RebuildTextOrderAsync_AnotherOrder_StoresTheKeysOfADatabaseWrittenInThatOrder(
        int databaseLevel,
        int efLevel,
        ScimTextOrder stored,
        ScimTextOrder configured
    )
    {
        // Arrange
        string[] expected;
        await using (var fresh = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken))
        {
            await using var reference = await ScimTextOrderLab.StartAsync(fresh, TestCancellationToken);
            var written = reference.Open(configured);
            await written.CreateLabelsAsync(TestCancellationToken);
            await written.CreateGroupsAsync(TestCancellationToken);
            expected = await written.ReadKeysAsync(TestCancellationToken);
        }

        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await ScimTextOrderLab.StartAsync(database, TestCancellationToken);
        var before = lab.Open(stored);
        await before.CreateLabelsAsync(TestCancellationToken);
        await before.CreateGroupsAsync(TestCancellationToken);
        var host = lab.Open(configured);

        // Act
        var rewritten = await host.RebuildAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimTextOrderValues.Codes.Length + 4, rewritten);
        Assert.Equal(expected, await host.ReadKeysAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RebuildTextOrderAsync_MoreResourcesThanOnePage_RewritesEveryResource(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        const int count = 130;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await ScimTextOrderLab.StartAsync(database, TestCancellationToken);
        var before = lab.Open(ScimTextOrder.CodePoint);
        for (var index = 0; index < count; index++)
        {
            await before.CreateLabelAsync(FormattableString.Invariant($"L{index}"), TestCancellationToken);
        }

        var host = lab.Open(ScimTextOrder.UnicodeCollation);

        // Act
        var rewritten = await host.RebuildAsync(TestCancellationToken);

        // Assert
        Assert.Equal(count, rewritten);
        await host.AssertIdKeysAsync(ScimTextOrder.UnicodeCollation, TestCancellationToken);
    }

    [Theory]
    [DatabaseLines]
    public async Task RebuildTextOrderAsync_TransientFailureUnderARetryingStrategy_StartsAgainAndRewritesEveryKey(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await ScimTextOrderLab.StartRetryingAsync(database, TestCancellationToken);
        var before = lab.Open(ScimTextOrder.CodePoint);
        await before.CreateLabelsAsync(TestCancellationToken);
        var failure = new ScimFirstCommandFailure(
            command => ScimDecisionGate.IsStatement(command, "UPDATE", "Org_ScimResources"),
            () => new ScimTransientFailure());

        var host = lab.Open(ScimTextOrder.UnicodeCollation, failure);

        // Act
        var rewritten = await host.RebuildAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimTextOrderValues.Codes.Length, rewritten);
        Assert.True(failure.Matches > ScimTextOrderValues.Codes.Length);
        await host.AssertIdKeysAsync(ScimTextOrder.UnicodeCollation, TestCancellationToken);
    }

    [Theory]
    [DatabaseLines]
    public async Task RebuildTextOrderAsync_StoredOrderAlreadyMatches_ReturnsZero(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await ScimTextOrderLab.StartAsync(database, TestCancellationToken);
        await lab
            .Open(ScimTextOrder.CodePoint)
            .CreateLabelAsync("a", TestCancellationToken);

        var host = lab.Open(ScimTextOrder.UnicodeCollation);
        await host.RebuildAsync(TestCancellationToken);

        // Act
        var rewritten = await host.RebuildAsync(TestCancellationToken);

        // Assert
        Assert.Equal(0, rewritten);
    }

    [Theory]
    [DatabaseLines]
    public async Task RebuildTextOrderAsync_CatalogWithoutAStoredType_ThrowsAndKeepsTheStoredOrder(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await ScimTextOrderLab.StartAsync(database, TestCancellationToken);
        var before = lab.Open(ScimTextOrder.CodePoint);
        await before.CreateLabelsAsync(TestCancellationToken);
        var expected = await before.ReadKeysAsync(TestCancellationToken);
        var host = lab.Open(ScimTextOrder.UnicodeCollation);

        // Act
        var failure = await Record.ExceptionAsync(() => host.Store.RebuildTextOrderAsync(
            ScimResourceCatalog.Standard,
            TestCancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
        Assert.Equal(expected, await before.ReadKeysAsync(TestCancellationToken));
        Assert.Equal(
            ScimTextOrderValues.Ordered[ScimTextOrder.CodePoint],
            await before.FindAsync(Labels("code"), TestCancellationToken));
    }

    [Theory]
    [DatabaseLines(ScimTextOrder.CodePoint, ScimTextOrder.UnicodeCollation)]
    [DatabaseLines(ScimTextOrder.UnicodeCollation, ScimTextOrder.CodePoint)]
    public async Task SearchAsync_CursorFromBeforeTheRebuild_Throws400InvalidCursor(
        int databaseLevel,
        int efLevel,
        ScimTextOrder stored,
        ScimTextOrder configured
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await ScimTextOrderLab.StartAsync(database, TestCancellationToken);
        var before = lab.Open(stored);
        await before.CreateLabelsAsync(TestCancellationToken);
        var page = await before.SearchAsync(Labels("externalId") with { Count = 3 }, TestCancellationToken);
        var host = lab.Open(configured);
        await host.RebuildAsync(TestCancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => host.SearchAsync(
            Labels("externalId") with
            {
                Count = 3,
                After = page.Next,
            },
            TestCancellationToken));

        // Assert
        var error = Assert.IsType<ScimProtocolException>(failure);
        Assert.Equal(400, error.Status);
        Assert.Equal("invalidCursor", error.ScimType);
    }

    private static void AssertMismatch(
        Exception? failure
    )
    {
        var error = Assert.IsType<ScimProtocolException>(failure);
        Assert.Equal(503, error.Status);
        Assert.Equal("The configured text order differs from the order of the stored sort keys.", error.Message);
    }
}
