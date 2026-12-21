namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimUniquePolicySpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_InAnotherContext_ReleasesTheClaimWhileTheFirstContextStillTracksIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var released = await ReleasedClaim.StartAsync(Server, databaseLevel, efLevel);

        // Act
        await released.DeleteInTheWriterAsync();

        // Assert
        Assert.Empty(
            await released
                .Writer
                .Set<ScimAttributeClaim>()
                .AsNoTracking()
                .ToListAsync(TestCancellationToken));

        Assert.Equal(
            EntityState.Unchanged,
            released.Rig.Db.Entry(released.Former)
                .State);
    }

    [Theory]
    [DatabaseLines]
    public async Task ActivateAttributeUniquenessAsync_ClaimReleasedInAnotherContext_ClaimsTheNewOwnerUnderTheSameKey(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var released = await ReleasedClaim.StartAsync(Server, databaseLevel, efLevel);
        await released.DeleteInTheWriterAsync();
        var second = await CreateStore(released.Writer)
            .CreateAsync(
                ScimUniquePolicyValues.Main,
                released.Original,
                Data(released.Original, "ALPHA"),
                TestCancellationToken);

        // Act
        var claimed = await released.Rig.Store.ActivateAttributeUniquenessAsync(
            ScimUniquePolicyValues.Main,
            new ScimResourceCatalog([released.Unique]),
            released.Original.BaseSchema,
            "code",
            (_, _, _, _) => true,
            TestCancellationToken);

        // Assert
        Assert.Equal(1, claimed);
        var claim = await released
            .Writer
            .Set<ScimAttributeClaim>()
            .AsNoTracking()
            .SingleAsync(TestCancellationToken);

        Assert.Equal(released.Former.Claim, claim.Claim);
        var owner = await released
            .Writer
            .Set<ScimResourceRecord>()
            .AsNoTracking()
            .SingleAsync(TestCancellationToken);

        Assert.Equal(IdOf(second), owner.Id);
        Assert.Equal(owner.StorageKey, claim.StorageKey);
    }

    [Theory]
    [DatabaseLines(ScimAttributeType.WholeNumber, "-0", "sort-key")]
    [DatabaseLines(ScimAttributeType.WholeNumber, "-0", "number-order")]
    [DatabaseLines(ScimAttributeType.WholeNumber, "-0", "sort-bucket")]
    [DatabaseLines(ScimAttributeType.FractionalNumber, "12.300", "sort-key")]
    [DatabaseLines(ScimAttributeType.FractionalNumber, "12.300", "number-order")]
    [DatabaseLines(ScimAttributeType.FractionalNumber, "12.300", "sort-bucket")]
    public async Task ActivateAttributeUniquenessAsync_StoredNumberWithACorruptKey_ThrowsWithoutPolicyOrClaim(
        int databaseLevel,
        int efLevel,
        ScimAttributeType kind,
        string value,
        string corruption
    )
    {
        // Arrange
        await using var numbers = await NumberClaims.StartAsync(Server, databaseLevel, efLevel, kind, value);
        await numbers.CorruptAsync(corruption);

        // Act
        var error = await Record.ExceptionAsync(numbers.ActivateAsync);

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Equal(0, await numbers.Rig.CountPoliciesAsync(TestCancellationToken));
        Assert.Equal(0, await numbers.Rig.CountClaimsAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines(ScimAttributeType.WholeNumber, "-0")]
    [DatabaseLines(ScimAttributeType.FractionalNumber, "12.300")]
    public async Task ActivateAttributeUniquenessAsync_StoredNumberWithVerifiedKeys_ClaimsIt(
        int databaseLevel,
        int efLevel,
        ScimAttributeType kind,
        string value
    )
    {
        // Arrange
        await using var numbers = await NumberClaims.StartAsync(Server, databaseLevel, efLevel, kind, value);
        await numbers.ArrangeCorruptionsRepairedAsync();

        // Act
        var claimed = await numbers.ActivateAsync();

        // Assert
        Assert.Equal(1, claimed);
    }

    [Theory]
    [DatabaseLines(ScimAttributeType.WholeNumber, "-0", "0")]
    [DatabaseLines(ScimAttributeType.FractionalNumber, "12.300", "1.23e1")]
    public async Task CreateAsync_EquivalentSpellingOfAClaimedNumber_Returns409Uniqueness(
        int databaseLevel,
        int efLevel,
        ScimAttributeType kind,
        string value,
        string equivalent
    )
    {
        // Arrange
        await using var numbers = await NumberClaims.StartAsync(Server, databaseLevel, efLevel, kind, value);
        await numbers.ArrangeCorruptionsRepairedAsync();
        await numbers.ActivateAsync();

        // Act
        var error = await Record.ExceptionAsync(() => numbers.Rig.Store.CreateAsync(
            ScimUniquePolicyValues.Main,
            numbers.Unique,
            NumberClaims.Number(numbers.Unique, equivalent),
            TestCancellationToken));

        // Assert
        var conflict = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("uniqueness", conflict.ScimType);
        Assert.Equal(409, conflict.Status);
    }

    /// <summary>
    /// A unique code claimed by Alpha through the first context, which keeps tracking the claim while a second
    /// context deletes Alpha.
    /// </summary>
    private sealed class ReleasedClaim : IAsyncDisposable
    {
        private readonly string _firstId;

        private ReleasedClaim(
            UniqueStore rig,
            string firstId,
            ScimAttributeClaim former
        )
        {
            Rig = rig;
            _firstId = firstId;
            Former = former;
            Writer = new Host(rig.Options);
        }

        internal UniqueStore Rig { get; }

        internal Host Writer { get; }

        internal ScimAttributeClaim Former { get; }

        internal ScimResourceTypeDefinition Original { get; } = Asset(ScimUniqueness.None);

        internal ScimResourceTypeDefinition Unique { get; } = Asset(ScimUniqueness.Server);

        public async ValueTask DisposeAsync()
        {
            await Writer.DisposeAsync();
            await Rig.DisposeAsync();
        }

        internal static async Task<ReleasedClaim> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel
        )
        {
            var rig = await UniqueStore.StartAsync(server, databaseLevel, efLevel);
            var unique = Asset(ScimUniqueness.Server);
            var first = await rig.Store.CreateAsync(
                ScimUniquePolicyValues.Main,
                unique,
                Data(unique, "Alpha"),
                TestCancellationToken);

            var former = await rig
                .Db
                .Set<ScimAttributeClaim>()
                .AsTracking()
                .SingleAsync(TestCancellationToken);

            return new ReleasedClaim(rig, IdOf(first), former);
        }

        internal Task DeleteInTheWriterAsync() => CreateStore(Writer)
            .DeleteAsync(ScimUniquePolicyValues.Main, Unique, _firstId, null, TestCancellationToken);
    }

    /// <summary>
    /// One stored number of the given kind before it becomes unique; its stored sort keys can be corrupted and
    /// restored.
    /// </summary>
    private sealed class NumberClaims : IAsyncDisposable
    {
        private readonly ScimAttributeRecord _stored;

        private NumberClaims(
            UniqueStore rig,
            ScimAttributeType kind,
            ScimAttributeRecord stored
        )
        {
            Rig = rig;
            _stored = stored;
            Original = AssetWithNumber(kind, ScimUniqueness.None);
            Unique = AssetWithNumber(kind, ScimUniqueness.Server);
        }

        internal UniqueStore Rig { get; }

        private ScimResourceTypeDefinition Original { get; }

        internal ScimResourceTypeDefinition Unique { get; }

        private IQueryable<ScimAttributeRecord> Values => Rig
            .Db
            .Set<ScimAttributeRecord>()
            .Where(row => row.AttributePath == "amount");

        public ValueTask DisposeAsync() => Rig.DisposeAsync();

        internal static async Task<NumberClaims> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            ScimAttributeType kind,
            string value
        )
        {
            var rig = await UniqueStore.StartAsync(server, databaseLevel, efLevel);
            var original = AssetWithNumber(kind, ScimUniqueness.None);
            await rig.Store.CreateAsync(
                ScimUniquePolicyValues.Main,
                original,
                Number(original, value),
                TestCancellationToken);

            var stored = await rig
                .Db
                .Set<ScimAttributeRecord>()
                .Where(row => row.AttributePath == "amount")
                .AsNoTracking()
                .SingleAsync(TestCancellationToken);

            return new NumberClaims(rig, kind, stored);
        }

        internal static ScimResourceInput Number(
            ScimResourceTypeDefinition type,
            string lexeme
        ) => ScimResourceInputValidator.Parse(
            Encoding.UTF8.GetBytes($$"""{"schemas":["urn:example:Asset"],"amount":{{lexeme}}}"""),
            type);

        internal Task<int> ActivateAsync() => Rig.Store.ActivateAttributeUniquenessAsync(
            ScimUniquePolicyValues.Main,
            new ScimResourceCatalog([Unique]),
            Original.BaseSchema,
            "amount",
            (_, _, _, _) => true,
            TestCancellationToken);

        /// <summary>Corrupts the text sort key, the number order or the sort bucket of the stored number.</summary>
        internal Task<int> CorruptAsync(
            string corruption
        ) => corruption switch
        {
            "sort-key" => Values.ExecuteUpdateAsync(
                setters => setters.SetProperty(row => row.ScalarSortKey, "FF"),
                TestCancellationToken),
            "number-order" => Values.ExecuteUpdateAsync(
                setters => setters.SetProperty(row => row.NumberOrder, [255]),
                TestCancellationToken),
            "sort-bucket" => Values.ExecuteUpdateAsync(
                setters => setters.SetProperty(row => row.ScalarSortBucket, _stored.ScalarSortBucket + 1),
                TestCancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(corruption)),
        };

        /// <summary>Restores every key of the stored number.</summary>
        private Task<int> RestoreAsync() => Values.ExecuteUpdateAsync(
            setters => setters
                .SetProperty(row => row.ScalarSortKey, _stored.ScalarSortKey)
                .SetProperty(row => row.NumberOrder, _stored.NumberOrder)
                .SetProperty(row => row.ScalarSortBucket, _stored.ScalarSortBucket),
            TestCancellationToken);

        /// <summary>Lets an activation fail on each corrupt key in turn and restores the key each time.</summary>
        internal async Task ArrangeCorruptionsRepairedAsync()
        {
            foreach (var corruption in new[] { "sort-key", "number-order", "sort-bucket" })
            {
                await CorruptAsync(corruption);
                _ = await Record.ExceptionAsync(ActivateAsync);
                await RestoreAsync();
            }
        }

        private static ScimResourceTypeDefinition AssetWithNumber(
            ScimAttributeType kind,
            ScimUniqueness mode
        ) => new(
            "Asset",
            "/Assets",
            new ScimSchemaDefinition(
                ScimUniquePolicyValues.Schema,
                "Asset",
                [new ScimAttributeDefinition("amount", kind, uniqueness: mode)]));
    }
}
