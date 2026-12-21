namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimUniquePolicySpecification<TServer>
{
    [Theory]
    [DatabaseLines(ScimUniqueness.Server)]
    [DatabaseLines(ScimUniqueness.Global)]
    public async Task ActivateAttributeUniquenessAsync_PreviousSchemaWithAnotherComparison_ThrowsForThePreviousSchema(
        int databaseLevel,
        int efLevel,
        ScimUniqueness mode
    )
    {
        // Arrange
        await using var backfill = await Backfill.StartAsync(Server, databaseLevel, efLevel, mode);
        var incompatible = new ScimSchemaDefinition(
            ScimUniquePolicyValues.Schema,
            "Asset",
            [new ScimAttributeDefinition("code", ScimAttributeType.Text, caseExact: true)]);

        // Act
        var error = await Record.ExceptionAsync(() => backfill.Rig.Store.ActivateAttributeUniquenessAsync(
            ScimUniquePolicyValues.Main,
            backfill.Catalog,
            incompatible,
            "code",
            (_, _, _, _) => true,
            TestCancellationToken));

        // Assert
        Assert.Equal(
            "previousSchema",
            Assert.IsType<ArgumentException>(error)
                .ParamName);
    }

    [Theory]
    [DatabaseLines(ScimUniqueness.Server)]
    [DatabaseLines(ScimUniqueness.Global)]
    public async Task ActivateAttributeUniquenessAsync_PolicyDenied_Throws403(
        int databaseLevel,
        int efLevel,
        ScimUniqueness mode
    )
    {
        // Arrange
        await using var backfill = await Backfill.StartAsync(Server, databaseLevel, efLevel, mode);

        // Act
        var error = await Record.ExceptionAsync(() => backfill.ActivateAsync((_, _, _, _) => false));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines(ScimUniqueness.Server)]
    [DatabaseLines(ScimUniqueness.Global)]
    public async Task ActivateAttributeUniquenessAsync_StoredValuesConflict_ThrowsUniquenessWithoutPolicyOrClaim(
        int databaseLevel,
        int efLevel,
        ScimUniqueness mode
    )
    {
        // Arrange
        await using var backfill = await Backfill.StartAsync(Server, databaseLevel, efLevel, mode);

        // Act
        var error = await Record.ExceptionAsync(backfill.ActivateAsync);

        // Assert
        Assert.Equal(
            "uniqueness",
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);

        Assert.Equal(0, await backfill.Rig.CountPoliciesAsync(TestCancellationToken));
        Assert.Equal(0, await backfill.Rig.CountClaimsAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines(ScimUniqueness.Server)]
    [DatabaseLines(ScimUniqueness.Global)]
    public async Task ActivateAttributeUniquenessAsync_GrantRevokedDuringTheBackfill_Throws403WithoutClaims(
        int databaseLevel,
        int efLevel,
        ScimUniqueness mode
    )
    {
        // Arrange
        await using var backfill = await Backfill.StartAsync(Server, databaseLevel, efLevel, mode);
        await backfill.ArrangeConflictRemovedAsync();
        var checks = 0;

        // Act
        var error = await Record.ExceptionAsync(() => backfill.ActivateAsync((_, _, _, _) => ++checks == 1));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.Equal(0, await backfill.Rig.CountClaimsAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines(ScimUniqueness.Server)]
    [DatabaseLines(ScimUniqueness.Global)]
    public async Task ActivateAttributeUniquenessAsync_ConflictRemoved_BackfillsTheRemainingValue(
        int databaseLevel,
        int efLevel,
        ScimUniqueness mode
    )
    {
        // Arrange
        await using var backfill = await Backfill.StartAsync(Server, databaseLevel, efLevel, mode);
        await backfill.ArrangeConflictRemovedAsync();

        // Act
        var claimed = await backfill.ActivateAsync();

        // Assert
        Assert.Equal(1, claimed);
    }

    [Theory]
    [DatabaseLines(ScimUniqueness.Server)]
    [DatabaseLines(ScimUniqueness.Global)]
    public async Task ActivateAttributeUniquenessAsync_RepeatedAfterTheBackfill_ClaimsNothing(
        int databaseLevel,
        int efLevel,
        ScimUniqueness mode
    )
    {
        // Arrange
        await using var backfill = await Backfill.StartAsync(Server, databaseLevel, efLevel, mode);
        await backfill.ArrangeActivatedAsync();

        // Act
        var claimed = await backfill.ActivateAsync();

        // Assert
        Assert.Equal(0, claimed);
    }

    [Theory]
    [DatabaseLines(ScimUniqueness.Server, "older")]
    [DatabaseLines(ScimUniqueness.Global, "older")]
    [DatabaseLines(ScimUniqueness.Server, "without-attribute")]
    [DatabaseLines(ScimUniqueness.Global, "without-attribute")]
    public async Task CreateAsync_DeclarationOlderThanTheActivatedPolicy_Returns503(
        int databaseLevel,
        int efLevel,
        ScimUniqueness mode,
        string declaration
    )
    {
        // Arrange
        await using var backfill = await Backfill.StartAsync(Server, databaseLevel, efLevel, mode);
        await backfill.ArrangeActivatedAsync();
        await using var otherSession = new Host(backfill.Rig.Options);
        var live = CreateStore(otherSession);
        var (type, input) = Backfill.OlderDeclaration(declaration);

        // Act
        var error = await Record.ExceptionAsync(() => live.CreateAsync(
            ScimUniquePolicyValues.Main,
            type,
            input,
            TestCancellationToken));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines(ScimUniqueness.Server)]
    [DatabaseLines(ScimUniqueness.Global)]
    public async Task CreateAsync_DuplicateUnderTheActivatedPolicy_Returns409(
        int databaseLevel,
        int efLevel,
        ScimUniqueness mode
    )
    {
        // Arrange
        await using var backfill = await Backfill.StartAsync(Server, databaseLevel, efLevel, mode);
        await backfill.ArrangeActivatedAsync();
        await using var otherSession = new Host(backfill.Rig.Options);

        // Act
        var error = await Record.ExceptionAsync(() => CreateStore(otherSession)
            .CreateAsync(
                ScimUniquePolicyValues.Main,
                backfill.Unique,
                Data(backfill.Unique, "alpha"),
                TestCancellationToken));

        // Assert
        Assert.Equal(
            409,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines(ScimUniqueness.Server)]
    public async Task CreateAsync_OlderDeclarationInAnInventoryWithoutServerUniqueness_Succeeds(
        int databaseLevel,
        int efLevel,
        ScimUniqueness mode
    )
    {
        // Arrange
        await using var backfill = await Backfill.StartAsync(Server, databaseLevel, efLevel, mode);
        await backfill.ArrangeActivatedAsync();
        await using var otherSession = new Host(backfill.Rig.Options);

        // Act
        var created = await CreateStore(otherSession)
            .CreateAsync(
                ScimUniquePolicyValues.Other,
                backfill.Original,
                Data(backfill.Original, "Alpha"),
                TestCancellationToken);

        // Assert
        Assert.Equal(1, created.Revision);
    }

    [Theory]
    [DatabaseLines(ScimUniqueness.Global)]
    public async Task CreateAsync_OlderDeclarationInAnotherInventoryUnderGlobalUniqueness_Returns503(
        int databaseLevel,
        int efLevel,
        ScimUniqueness mode
    )
    {
        // Arrange
        await using var backfill = await Backfill.StartAsync(Server, databaseLevel, efLevel, mode);
        await backfill.ArrangeActivatedAsync();
        await using var otherSession = new Host(backfill.Rig.Options);

        // Act
        var error = await Record.ExceptionAsync(() => CreateStore(otherSession)
            .CreateAsync(
                ScimUniquePolicyValues.Other,
                backfill.Original,
                Data(backfill.Original, "fresh"),
                TestCancellationToken));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines(ScimUniqueness.Server)]
    [DatabaseLines(ScimUniqueness.Global)]
    public async Task CreateAsync_NewValueUnderTheActivatedPolicy_AddsItsClaim(
        int databaseLevel,
        int efLevel,
        ScimUniqueness mode
    )
    {
        // Arrange
        await using var backfill = await Backfill.StartAsync(Server, databaseLevel, efLevel, mode);
        await backfill.ArrangeActivatedAsync();
        await using var otherSession = new Host(backfill.Rig.Options);

        // Act
        await CreateStore(otherSession)
            .CreateAsync(
                ScimUniquePolicyValues.Main,
                backfill.Unique,
                Data(backfill.Unique, "fresh"),
                TestCancellationToken);

        // Assert
        Assert.Equal(2, await backfill.Rig.CountClaimsAsync(TestCancellationToken));
    }

    /// <summary>
    /// Two codes that differ only in case, Alpha in the main inventory and ALPHA in the main inventory for server
    /// uniqueness or in the other inventory for global uniqueness, before the code becomes unique.
    /// </summary>
    private sealed class Backfill : IAsyncDisposable
    {
        private readonly ScimUniqueness _mode;
        private string? _secondId;

        private Backfill(
            UniqueStore rig,
            ScimUniqueness mode
        )
        {
            Rig = rig;
            _mode = mode;
            Unique = Asset(mode);
            Catalog = new ScimResourceCatalog([Unique]);
        }

        internal UniqueStore Rig { get; }

        internal ScimResourceTypeDefinition Original { get; } = Asset(ScimUniqueness.None);

        internal ScimResourceTypeDefinition Unique { get; }

        internal ScimResourceCatalog Catalog { get; }

        private ScimProvisioningScope Destination => _mode == ScimUniqueness.Global
            ? ScimUniquePolicyValues.Other
            : ScimUniquePolicyValues.Main;

        public ValueTask DisposeAsync() => Rig.DisposeAsync();

        internal static async Task<Backfill> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            ScimUniqueness mode
        )
        {
            var backfill = new Backfill(await UniqueStore.StartAsync(server, databaseLevel, efLevel, "T_"), mode);
            var store = backfill.Rig.Store;
            await store.CreateAsync(
                ScimUniquePolicyValues.Main,
                backfill.Original,
                Data(backfill.Original, "Alpha"),
                TestCancellationToken);

            var second = await store.CreateAsync(
                backfill.Destination,
                backfill.Original,
                Data(backfill.Original, "ALPHA"),
                TestCancellationToken);

            backfill._secondId = IdOf(second);

            return backfill;
        }

        /// <summary>Builds an older declaration: the type without uniqueness, or a type without the code.</summary>
        internal static (ScimResourceTypeDefinition Type, ScimResourceInput Input) OlderDeclaration(
            string declaration
        )
        {
            if (declaration == "older")
            {
                var original = Asset(ScimUniqueness.None);
                return (original, Data(original, "fresh"));
            }

            var removed = new ScimResourceTypeDefinition(
                "Asset",
                "/Assets",
                new ScimSchemaDefinition(
                    ScimUniquePolicyValues.Schema,
                    "Asset",
                    [new ScimAttributeDefinition("label", ScimAttributeType.Text)]));

            return (removed,
                ScimResourceInputValidator.Parse(
                    """{"schemas":["urn:example:Asset"],"label":"new"}"""u8.ToArray(),
                    removed));
        }

        /// <summary>Activates the policy with a grant that allows exactly this activation.</summary>
        internal Task<int> ActivateAsync() => ActivateAsync((actor, schema, path, level)
            => actor == ScimUniquePolicyValues.Main
            && schema == ScimUniquePolicyValues.Schema
            && path == "code"
            && level == _mode);

        internal Task<int> ActivateAsync(
            Func<ScimProvisioningScope, string, string, ScimUniqueness, bool> grant
        ) => Rig.Store.ActivateAttributeUniquenessAsync(
            ScimUniquePolicyValues.Main,
            Catalog,
            Original.BaseSchema,
            "code",
            grant,
            TestCancellationToken);

        /// <summary>
        /// Runs the incompatible, the denied and the conflicting activation and deletes the conflict.
        /// </summary>
        internal async Task ArrangeConflictRemovedAsync()
        {
            _ = await Record.ExceptionAsync(() => ActivateAsync((_, _, _, _) => false));
            _ = await Record.ExceptionAsync(ActivateAsync);
            var id = _secondId ?? throw new InvalidOperationException("No conflicting code was created.");
            await Rig.Store.DeleteAsync(Destination, Original, id, null, TestCancellationToken);
        }

        /// <summary>Removes the conflict, runs the revoked activation and activates the policy.</summary>
        internal async Task ArrangeActivatedAsync()
        {
            await ArrangeConflictRemovedAsync();
            var checks = 0;
            _ = await Record.ExceptionAsync(() => ActivateAsync((_, _, _, _) => ++checks == 1));
            await ActivateAsync();
        }
    }
}
