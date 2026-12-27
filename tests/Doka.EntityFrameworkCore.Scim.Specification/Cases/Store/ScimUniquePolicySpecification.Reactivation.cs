namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimUniquePolicySpecification<TServer>
{
    private const string MismatchedKey = "The stored reference requires a separate comparison-key migration.";
    private const string MissingClaim = "A stored reference lacks its uniqueness claim.";
    private const string ForeignClaim = "The uniqueness claim of a stored reference belongs to another resource.";

    [Theory]
    [DatabaseLines("v2", "match-key", MismatchedKey)]
    [DatabaseLines("v12", "match-key", MismatchedKey)]
    [DatabaseLines("v2", "sort-key", MismatchedKey)]
    [DatabaseLines("v12", "sort-key", MismatchedKey)]
    [DatabaseLines("v2", "sort-bucket", MismatchedKey)]
    [DatabaseLines("v12", "sort-bucket", MismatchedKey)]
    [DatabaseLines("v2", "missing-claim", MissingClaim)]
    [DatabaseLines("v12", "missing-claim", MissingClaim)]
    [DatabaseLines("v2", "foreign-claim", ForeignClaim)]
    [DatabaseLines("v12", "foreign-claim", ForeignClaim)]
    [DatabaseLines("v2", "copied-link", ForeignClaim)]
    [DatabaseLines("v12", "copied-link", ForeignClaim)]
    [DatabaseLines("v2", "invalid-link", "A stored reference is invalid for its declared target.")]
    [DatabaseLines("v12", "invalid-link", "A stored reference is invalid for its declared target.")]
    public async Task ActivateAttributeUniquenessAsync_RepeatedOverADamagedReference_ThrowsWithoutAChange(
        int databaseLevel,
        int efLevel,
        string mount,
        string damage,
        string expected
    )
    {
        // Arrange
        await using var active = await ActiveReferences.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            ScimUniqueness.Server,
            mount);

        await active.CreateAsync(active.Main, 2);
        await active.ActivateAsync();
        await active.DamageLastAsync(active.Main, damage);
        var before = await active.ReadStateAsync();

        // Act
        var error = await Record.ExceptionAsync(active.ActivateAsync);

        // Assert
        Assert.Equal(
            expected,
            Assert.IsType<InvalidOperationException>(error)
                .Message);

        Assert.Equal(before, await active.ReadStateAsync());
    }

    [Theory]
    [DatabaseLines("v2", ScimUniqueness.Server)]
    [DatabaseLines("v12", ScimUniqueness.Server)]
    [DatabaseLines("v2", ScimUniqueness.Global)]
    [DatabaseLines("v12", ScimUniqueness.Global)]
    public async Task ActivateAttributeUniquenessAsync_RepeatedOverIntactReferences_ReturnsZeroWithoutAChange(
        int databaseLevel,
        int efLevel,
        string mount,
        ScimUniqueness mode
    )
    {
        // Arrange
        await using var active = await ActiveReferences.StartAsync(Server, databaseLevel, efLevel, mode, mount);
        await active.CreateAsync(active.Main, 2);
        await active.CreateAsync(active.Other, 1);
        await active.ActivateAsync();
        var before = await active.ReadStateAsync();

        // Act
        var claimed = await active.ActivateAsync();

        // Assert
        Assert.Equal(0, claimed);
        Assert.Equal(before, await active.ReadStateAsync());
    }

    [Theory]
    [DatabaseLines("v2")]
    [DatabaseLines("v12")]
    public async Task ActivateAttributeUniquenessAsync_RepeatedOverEquivalentLinksOfOneResource_ReturnsZero(
        int databaseLevel,
        int efLevel,
        string mount
    )
    {
        // Arrange
        await using var active = await ActiveReferences.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            ScimUniqueness.Server,
            mount);

        await active.CreateAsync(active.Main, "Assets/a%3ab", $"https://example.test/{mount}/Assets/a%3Ab");
        await active.ActivateAsync();

        // Act
        var claimed = await active.ActivateAsync();

        // Assert
        Assert.Equal(0, claimed);
        Assert.Equal(1, await active.Rig.CountClaimsAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ActivateAttributeUniquenessAsync_RepeatedOverAnEmptyInventory_ReturnsZero(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var active = await ActiveReferences.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            ScimUniqueness.Server);

        await active.ActivateAsync();

        // Act
        var claimed = await active.ActivateAsync();

        // Assert
        Assert.Equal(0, claimed);
        Assert.Equal(1, await active.Rig.CountPoliciesAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines("sort-key")]
    [DatabaseLines("missing-claim")]
    public async Task ActivateAttributeUniquenessAsync_RepeatedWithTheDamageOnTheLastPage_Throws(
        int databaseLevel,
        int efLevel,
        string damage
    )
    {
        // Arrange
        await using var active = await ActiveReferences.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            ScimUniqueness.Server);

        await active.CreateAsync(active.Main, ActiveReferences.PageSize + 1);
        await active.ActivateAsync();
        await active.DamageLastAsync(active.Main, damage);

        // Act
        var error = await Record.ExceptionAsync(active.ActivateAsync);

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Theory]
    [DatabaseLines]
    public async Task ActivateAttributeUniquenessAsync_ServerRuleRepeatedWithDamageInAnotherSource_ReturnsZero(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var active = await ActiveReferences.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            ScimUniqueness.Server);

        await active.CreateAsync(active.Main, 1);
        await active.CreateAsync(active.Other, 1);
        await active.ActivateAsync();
        await active.DamageLastAsync(active.Other, "sort-key");

        // Act
        var claimed = await active.ActivateAsync();

        // Assert
        Assert.Equal(0, claimed);
    }

    [Theory]
    [DatabaseLines("sort-key")]
    [DatabaseLines("missing-claim")]
    public async Task ActivateAttributeUniquenessAsync_GlobalRuleRepeatedWithDamageInAnotherSource_Throws(
        int databaseLevel,
        int efLevel,
        string damage
    )
    {
        // Arrange
        await using var active = await ActiveReferences.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            ScimUniqueness.Global);

        await active.CreateAsync(active.Main, 1);
        await active.CreateAsync(active.Other, 1);
        await active.ActivateAsync();
        await active.DamageLastAsync(active.Other, damage);

        // Act
        var error = await Record.ExceptionAsync(active.ActivateAsync);

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Theory]
    [DatabaseLines]
    public async Task ActivateAttributeUniquenessAsync_GlobalRuleRepeated_ResolvesTheReferenceTypesOncePerSource(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var active = await ActiveReferences.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            ScimUniqueness.Global);

        await active.CreateAsync(active.Main, 3);
        await active.CreateAsync(active.Other, 3);
        await active.ActivateAsync();
        List<string> resolved = [];

        // Act
        var claimed = await active.ActivateAsync((_, source) =>
        {
            resolved.Add(source);

            return [];
        });

        // Assert
        Assert.Equal(0, claimed);
        Assert.Equal([active.Main.SourceId, active.Other.SourceId], resolved.Order(StringComparer.Ordinal));
    }

    [Theory]
    [DatabaseLines]
    public async Task ActivateAttributeUniquenessAsync_RepeatedWithOtherReferenceTypes_Returns503(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var active = await ActiveReferences.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            ScimUniqueness.Server);

        await active.CreateAsync(active.Main, 1);
        await active.ActivateAsync();

        // Act
        var error = await Record.ExceptionAsync(() => active.ActivateAsync((_, _) => [ScimIdentityResourceTypes.User]));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task ActivateAttributeUniquenessAsync_RepeatedWithoutAGrant_Throws403BeforeAnyRead(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var active = await ActiveReferences.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            ScimUniqueness.Server);

        await active.CreateAsync(active.Main, 1);
        await active.ActivateAsync();
        var before = active.Reads.Count;

        // Act
        var error = await Record.ExceptionAsync(() => active.ActivateAsync(
            (_, _, _, _) => false,
            TestCancellationToken));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.Equal(before, active.Reads.Count);
    }

    [Theory]
    [DatabaseLines]
    public async Task ActivateAttributeUniquenessAsync_GrantRevokedDuringTheRepeatedCheck_Throws403(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var active = await ActiveReferences.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            ScimUniqueness.Server);

        await active.CreateAsync(active.Main, 1);
        await active.ActivateAsync();
        var granted = true;
        active.Reads.Before(
            ScimAttributeClaim.TableSuffix,
            () =>
            {
                granted = false;

                return Task.CompletedTask;
            });

        // Act
        var error = await Record.ExceptionAsync(() => active.ActivateAsync(
            (_, _, _, _) => granted,
            TestCancellationToken));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task ActivateAttributeUniquenessAsync_CanceledDuringTheRepeatedCheck_EndsWithoutAChange(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var active = await ActiveReferences.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            ScimUniqueness.Server);

        await active.CreateAsync(active.Main, 1);
        await active.ActivateAsync();
        var before = await active.ReadStateAsync();
        using var abort = CancellationTokenSource.CreateLinkedTokenSource(TestCancellationToken);
        active.Reads.Before(ScimAttributeClaim.TableSuffix, abort.CancelAsync);

        // Act
        var error = await Record.ExceptionAsync(() => active.ActivateAsync((_, _, _, _) => true, abort.Token));

        // Assert
        Assert.IsType<OperationCanceledException>(error, exactMatch: false);
        Assert.Equal(before, await active.ReadStateAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task ActivateAttributeUniquenessAsync_RepeatedOverMoreResources_ReadsPerPageAndNotPerResource(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var active = await ActiveReferences.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            ScimUniqueness.Server);

        await active.CreateAsync(active.Main, 2);
        await active.ActivateAsync();

        // Act
        var few = await active.CountReadsAsync();
        await active.CreateAsync(active.Main, ActiveReferences.PageSize - 2);
        var fullPage = await active.CountReadsAsync();
        await active.CreateAsync(active.Main, 1);
        var secondPage = await active.CountReadsAsync();

        // Assert
        Assert.Equal(few, fullPage);

        // WHY: One more page reads its resources, their references and the claims of those.
        Assert.Equal(few + 3, secondPage);
    }

    [Theory]
    [DatabaseLines]
    public async Task ActivateAttributeUniquenessAsync_WriterMovesAClaimDuringTheRepeatedCheck_ReportsNoDamage(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var active = await ActiveReferences.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            ScimUniqueness.Server);

        var id = (await active.CreateAsync(active.Main, 1))[0];
        await active.ActivateAsync();
        var signal = new TransactionSignal();
        var (db, connection) = await active.Rig.OpenSeparateAsync(signal);
        await using var writerConnection = connection;
        await using var writer = db;
        var writing = Task.FromResult<ScimResourceSnapshot?>(null);
        active.Reads.Before(
            ScimAttributeClaim.TableSuffix,
            () =>
            {
                // WHY: SQLite waits for its write lock on the calling thread, so the writer needs one of its own.
                // WHY: The test awaits the writer before it disposes the context.
                // ReSharper disable once AccessToDisposedClosure
                writing = Task.Run(() => RepeatWhileBusyAsync(() => active.ReplaceAsync(CreateStore(db), id)));

                return Task.WhenAny(signal.Started, writing);
            });

        // Act
        var claimed = await RepeatWhileBusyAsync(active.ActivateAsync);
        var written = await writing;
        var afterwards = await active.ActivateAsync();

        // Assert
        Assert.Equal(0, claimed);
        Assert.Equal(2, written?.Revision);
        Assert.Equal(0, afterwards);
    }

    /// <summary>Runs a unit again while the engine ends it for a conflict with a concurrent one.</summary>
    private static async Task<TResult?> RepeatWhileBusyAsync<TResult>(
        Func<Task<TResult>> unit
    )
    {
        for (var attempt = 1;; attempt++)
        {
            try
            {
                return await unit();
            }
            catch (ScimProtocolException error) when (error.Status == 503 && attempt < 10)
            {
                await Task.Yield();
            }
        }
    }
}
