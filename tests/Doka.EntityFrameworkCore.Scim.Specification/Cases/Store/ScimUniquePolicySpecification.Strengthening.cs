namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimUniquePolicySpecification<TServer>
{
    [Theory]
    [DatabaseLines("source")]
    [DatabaseLines("second")]
    public async Task ActivateAttributeUniquenessAsync_ServerUniquenessOnAnEmptyInventory_ClaimsNothing(
        int databaseLevel,
        int efLevel,
        string source
    )
    {
        // Arrange
        await using var rig = await UniqueStore.StartAsync(Server, databaseLevel, efLevel);
        var scope = new ScimProvisioningScope("tenant", source, "admin");

        // Act
        var claimed = await Strengthening.ActivateAsync(
            rig,
            scope,
            Asset(ScimUniqueness.None),
            Asset(ScimUniqueness.Server));

        // Assert
        Assert.Equal(0, claimed);
    }

    [Theory]
    [DatabaseLines]
    public async Task ActivateAttributeUniquenessAsync_ServerToGlobalWithAConflictAcrossInventories_Returns409(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var strengthening = await Strengthening.StartAsync(Server, databaseLevel, efLevel);

        // Act
        var error = await Record.ExceptionAsync(strengthening.ToGlobalAsync);

        // Assert
        var conflict = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(409, conflict.Status);
        Assert.Equal("uniqueness", conflict.ScimType);
    }

    [Theory]
    [DatabaseLines]
    public async Task ActivateAttributeUniquenessAsync_ServerToGlobalWithAConflict_KeepsBothInventoriesUnchanged(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var strengthening = await Strengthening.StartAsync(Server, databaseLevel, efLevel);

        // Act
        _ = await Record.ExceptionAsync(strengthening.ToGlobalAsync);

        // Assert
        Assert.Equal(2, await strengthening.Rig.CountClaimsAsync(TestCancellationToken));
        Assert.Equal(2, await strengthening.Rig.CountPoliciesAsync(TestCancellationToken));
        Assert.Equal(2, await strengthening.Rig.CountJournalAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ActivateAttributeUniquenessAsync_ServerToGlobalAfterTheConflictWasRemoved_ClaimsTheRemainingValue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var strengthening = await Strengthening.StartAsync(Server, databaseLevel, efLevel);
        await strengthening.ArrangeConflictRemovedAsync();

        // Act
        var claimed = await strengthening.ToGlobalAsync();

        // Assert
        Assert.Equal(1, claimed);
    }

    [Theory]
    [DatabaseLines]
    public async Task ActivateAttributeUniquenessAsync_ServerToGlobalRepeated_ClaimsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var strengthening = await Strengthening.StartAsync(Server, databaseLevel, efLevel);
        await strengthening.ArrangeGlobalAsync();

        // Act
        var claimed = await strengthening.ToGlobalAsync();

        // Assert
        Assert.Equal(0, claimed);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_ServerDeclarationAfterStrengtheningToGlobal_Returns503(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var strengthening = await Strengthening.StartAsync(Server, databaseLevel, efLevel);
        await strengthening.ArrangeGlobalAsync();

        // Act
        var error = await Record.ExceptionAsync(() => strengthening.Rig.Store.CreateAsync(
            ScimUniquePolicyValues.Other,
            strengthening.ServerUnique,
            Data(strengthening.ServerUnique, "Beta"),
            TestCancellationToken));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_DuplicateInAnotherInventoryUnderGlobalUniqueness_IsRejectedForUniqueness(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var strengthening = await Strengthening.StartAsync(Server, databaseLevel, efLevel);
        await strengthening.ArrangeGlobalAsync();

        // Act
        var error = await Record.ExceptionAsync(() => strengthening.Rig.Store.CreateAsync(
            ScimUniquePolicyValues.Other,
            strengthening.GlobalUnique,
            Data(strengthening.GlobalUnique, "alpha"),
            TestCancellationToken));

        // Assert
        Assert.Equal(
            "uniqueness",
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_ValueReleasedByTheOtherInventoryUnderGlobalUniqueness_TakesItsClaim(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var strengthening = await Strengthening.StartAsync(Server, databaseLevel, efLevel);
        await strengthening.ArrangeGlobalAsync();
        await strengthening.Rig.Store.DeleteAsync(
            ScimUniquePolicyValues.Main,
            strengthening.GlobalUnique,
            strengthening.FirstId,
            null,
            TestCancellationToken);

        // Act
        await strengthening.Rig.Store.CreateAsync(
            ScimUniquePolicyValues.Other,
            strengthening.GlobalUnique,
            Data(strengthening.GlobalUnique, "alpha"),
            TestCancellationToken);

        // Assert
        Assert.Equal(1, await strengthening.Rig.CountClaimsAsync(TestCancellationToken));
        Assert.Equal(
            1,
            await strengthening
                .Rig
                .Db
                .Set<ScimResourceRecord>()
                .CountAsync(TestCancellationToken));
    }

    /// <summary>
    /// Server uniqueness active in both inventories with Alpha in the main and ALPHA in the other one, before the
    /// main inventory strengthens the code to global uniqueness.
    /// </summary>
    private sealed class Strengthening : IAsyncDisposable
    {
        private string? _secondId;

        private Strengthening(
            UniqueStore rig,
            string firstId
        )
        {
            Rig = rig;
            FirstId = firstId;
        }

        internal UniqueStore Rig { get; }

        internal ScimResourceTypeDefinition ServerUnique { get; } = Asset(ScimUniqueness.Server);

        internal ScimResourceTypeDefinition GlobalUnique { get; } = Asset(ScimUniqueness.Global);

        internal string FirstId { get; }

        public ValueTask DisposeAsync() => Rig.DisposeAsync();

        internal static async Task<Strengthening> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel
        )
        {
            var rig = await UniqueStore.StartAsync(server, databaseLevel, efLevel);
            var original = Asset(ScimUniqueness.None);
            var serverUnique = Asset(ScimUniqueness.Server);
            foreach (var scope in new[] { ScimUniquePolicyValues.Main, ScimUniquePolicyValues.Other })
            {
                await ActivateAsync(rig, scope, original, serverUnique);
            }

            var first = await rig.Store.CreateAsync(
                ScimUniquePolicyValues.Main,
                serverUnique,
                Data(serverUnique, "Alpha"),
                TestCancellationToken);

            var second = await rig.Store.CreateAsync(
                ScimUniquePolicyValues.Other,
                serverUnique,
                Data(serverUnique, "ALPHA"),
                TestCancellationToken);

            return new Strengthening(rig, IdOf(first)) { _secondId = IdOf(second) };
        }

        internal static Task<int> ActivateAsync(
            UniqueStore rig,
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition previous,
            ScimResourceTypeDefinition next
        ) => rig.Store.ActivateAttributeUniquenessAsync(
            scope,
            new ScimResourceCatalog([next]),
            previous.BaseSchema,
            "code",
            (_, _, _, _) => true,
            TestCancellationToken);

        internal Task<int> ToGlobalAsync() => ActivateAsync(
            Rig,
            ScimUniquePolicyValues.Main,
            ServerUnique,
            GlobalUnique);

        /// <summary>
        /// Runs the conflicting strengthening and deletes the conflicting value of the other inventory.
        /// </summary>
        internal async Task ArrangeConflictRemovedAsync()
        {
            _ = await Record.ExceptionAsync(ToGlobalAsync);
            var id = _secondId ?? throw new InvalidOperationException("No conflicting value was created.");
            await Rig.Store.DeleteAsync(ScimUniquePolicyValues.Other, ServerUnique, id, null, TestCancellationToken);
        }

        internal async Task ArrangeGlobalAsync()
        {
            await ArrangeConflictRemovedAsync();
            await ToGlobalAsync();
        }
    }
}
