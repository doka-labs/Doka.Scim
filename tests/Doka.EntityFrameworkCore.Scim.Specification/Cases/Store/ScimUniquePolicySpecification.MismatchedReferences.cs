namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimUniquePolicySpecification<TServer>
{
    [Theory]
    [DatabaseLines("v2", "match-key")]
    [DatabaseLines("v12", "match-key")]
    [DatabaseLines("v2", "sort-key")]
    [DatabaseLines("v12", "sort-key")]
    [DatabaseLines("v2", "sort-bucket")]
    [DatabaseLines("v12", "sort-bucket")]
    public async Task ActivateAttributeUniquenessAsync_ReferenceWithAMismatchedKey_ThrowsWithoutPolicyOrClaim(
        int databaseLevel,
        int efLevel,
        string mount,
        string corruption
    )
    {
        // Arrange
        await using var references = await MismatchedReferences.StartAsync(Server, databaseLevel, efLevel, mount);
        await references.CorruptAsync(corruption);

        // Act
        var error = await Record.ExceptionAsync(references.ActivateAsync);

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Equal(0, await references.Rig.CountPoliciesAsync(TestCancellationToken));
        Assert.Equal(0, await references.Rig.CountClaimsAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines("v2")]
    [DatabaseLines("v12")]
    public async Task ReplaceAsync_ReferenceWithMismatchedSortKeys_RewritesTheCurrentSortKeys(
        int databaseLevel,
        int efLevel,
        string mount
    )
    {
        // Arrange
        await using var references = await MismatchedReferences.StartAsync(Server, databaseLevel, efLevel, mount);
        await references.ArrangeFailedActivationsAsync();

        // Act
        await references.ReplaceAsync();

        // Assert
        Assert.Equal(references.CurrentSort, await references.ReadSortAsync());
    }

    [Theory]
    [DatabaseLines("v2")]
    [DatabaseLines("v12")]
    public async Task ActivateAttributeUniquenessAsync_EquivalentReferenceSpelling_Returns409WithoutPolicyOrClaim(
        int databaseLevel,
        int efLevel,
        string mount
    )
    {
        // Arrange
        await using var references = await MismatchedReferences.StartAsync(Server, databaseLevel, efLevel, mount);
        await references.ArrangeEquivalentAsync();

        // Act
        var error = await Record.ExceptionAsync(references.ActivateAsync);

        // Assert
        var conflict = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(409, conflict.Status);
        Assert.Equal("uniqueness", conflict.ScimType);
        Assert.Equal(0, await references.Rig.CountPoliciesAsync(TestCancellationToken));
        Assert.Equal(0, await references.Rig.CountClaimsAsync(TestCancellationToken));
        Assert.Equal(
            2,
            await references
                .Rig
                .Db
                .Set<ScimResourceRecord>()
                .CountAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines("v2")]
    [DatabaseLines("v12")]
    public async Task ActivateAttributeUniquenessAsync_EquivalentReferenceRemoved_ClaimsTheRemainingReference(
        int databaseLevel,
        int efLevel,
        string mount
    )
    {
        // Arrange
        await using var references = await MismatchedReferences.StartAsync(Server, databaseLevel, efLevel, mount);
        await references.ArrangeEquivalentRemovedAsync();

        // Act
        var claimed = await references.ActivateAsync();

        // Assert
        Assert.Equal(1, claimed);
    }

    [Theory]
    [DatabaseLines("v2")]
    [DatabaseLines("v12")]
    public async Task ActivateAttributeUniquenessAsync_ReferencePolicyRepeated_ClaimsNothing(
        int databaseLevel,
        int efLevel,
        string mount
    )
    {
        // Arrange
        await using var references = await MismatchedReferences.StartAsync(Server, databaseLevel, efLevel, mount);
        await references.ArrangeActivatedAsync();

        // Act
        var claimed = await references.ActivateAsync();

        // Assert
        Assert.Equal(0, claimed);
    }

    /// <summary>
    /// A link to an asset id with an encoded colon below a mount with a version segment; its stored match and sort
    /// keys can be replaced by keys that do not match the assigned link.
    /// </summary>
    private sealed class MismatchedReferences : IAsyncDisposable
    {
        private readonly string _firstId;
        private readonly string _mismatched;
        private readonly string _mount;
        private readonly ScimProvisioningScope _source;
        private string? _secondId;

        private MismatchedReferences(
            UniqueStore rig,
            string mount,
            ScimProvisioningScope source,
            string firstId,
            string currentMatch,
            ReferenceSort currentSort
        )
        {
            Rig = rig;
            _mount = mount;
            _source = source;
            _firstId = firstId;
            CurrentMatch = currentMatch;
            CurrentSort = currentSort;
            _mismatched = mount == "v12"
                ? "https://example.test/Assets/a%3Ab"
                : "https://example.test/Assets/a%3ab";
        }

        internal UniqueStore Rig { get; }

        private string CurrentMatch { get; }

        internal ReferenceSort CurrentSort { get; }

        private IQueryable<ScimAttributeRecord> Values => Rig
            .Db
            .Set<ScimAttributeRecord>()
            .Where(row => row.AttributePath == "links.$ref");

        public ValueTask DisposeAsync() => Rig.DisposeAsync();

        internal static async Task<MismatchedReferences> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            string mount
        )
        {
            var rig = await UniqueStore.StartAsync(server, databaseLevel, efLevel);
            var source = new ScimProvisioningScope(
                "tenant",
                "feed",
                "admin",
                serviceBase: new Uri($"https://example.test/{mount}/"));

            var first = await rig.Store.CreateAsync(
                source,
                ScimUniquePolicyValues.MismatchedReferences.Original,
                Links("Assets/a%3ab", null),
                TestCancellationToken);

            var values = rig
                .Db
                .Set<ScimAttributeRecord>()
                .Where(row => row.AttributePath == "links.$ref")
                .AsNoTracking();

            var current = await values
                .Select(row => row.ReferenceMatchKey)
                .SingleAsync(TestCancellationToken);

            var sort = await values
                .Select(row => new ReferenceSort(row.ScalarSortKey, row.ScalarSortBucket))
                .SingleAsync(TestCancellationToken);

            var references = new MismatchedReferences(rig, mount, source, IdOf(first), current ?? string.Empty, sort);
            if (ScimIdentitySearchKeys.Match(references._mismatched) == current
                || ScimIdentitySearchKeys.Sort(references._mismatched) == sort.Key)
            {
                throw new InvalidOperationException("The mismatched link produces the current keys.");
            }

            return references;
        }

        internal Task<int> ActivateAsync() => Rig.Store.ActivateAttributeUniquenessAsync(
            _source,
            new ScimResourceCatalog([ScimUniquePolicyValues.MismatchedReferences.LinkedAsset(ScimUniqueness.Server)]),
            ScimUniquePolicyValues.MismatchedReferences.Original.BaseSchema,
            "links.$ref",
            (_, _, _, _) => true,
            TestCancellationToken);

        /// <summary>
        /// Replaces the match key, the sort key or the sort bucket by a key that does not match the link.
        /// </summary>
        internal Task<int> CorruptAsync(
            string corruption
        ) => corruption switch
        {
            "match-key" => Values.ExecuteUpdateAsync(
                setters => setters.SetProperty(row => row.ReferenceMatchKey, ScimIdentitySearchKeys.Match(_mismatched)),
                TestCancellationToken),
            "sort-key" => Values.ExecuteUpdateAsync(
                setters => setters.SetProperty(row => row.ScalarSortKey, ScimIdentitySearchKeys.Sort(_mismatched)),
                TestCancellationToken),
            "sort-bucket" => Values.ExecuteUpdateAsync(
                setters => setters.SetProperty(row => row.ScalarSortBucket, CurrentSort.Bucket + 1),
                TestCancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(corruption)),
        };

        internal Task<ReferenceSort> ReadSortAsync() => Values
            .AsNoTracking()
            .Select(row => new ReferenceSort(row.ScalarSortKey, row.ScalarSortBucket))
            .SingleAsync(TestCancellationToken);

        /// <summary>Replaces the asset with a new label and the same link.</summary>
        internal Task<ScimResourceSnapshot> ReplaceAsync() => Rig.Store.ReplaceAsync(
            _source,
            ScimUniquePolicyValues.MismatchedReferences.Original,
            _firstId,
            Links("Assets/a%3ab", "updated"),
            null,
            TestCancellationToken);

        /// <summary>
        /// Lets the activation fail on the mismatched match key and then on the mismatched sort key and bucket,
        /// restoring only the match key in between.
        /// </summary>
        internal async Task ArrangeFailedActivationsAsync()
        {
            await CorruptAsync("match-key");
            _ = await Record.ExceptionAsync(ActivateAsync);
            await Values.ExecuteUpdateAsync(
                setters => setters.SetProperty(row => row.ReferenceMatchKey, CurrentMatch),
                TestCancellationToken);

            await CorruptAsync("sort-key");
            _ = await Record.ExceptionAsync(ActivateAsync);
            await Values.ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(row => row.ScalarSortKey, CurrentSort.Key)
                    .SetProperty(row => row.ScalarSortBucket, CurrentSort.Bucket + 1),
                TestCancellationToken);

            _ = await Record.ExceptionAsync(ActivateAsync);
        }

        /// <summary>Repairs the keys by a replacement and creates an asset with an equivalent absolute link.</summary>
        internal async Task ArrangeEquivalentAsync()
        {
            await ArrangeFailedActivationsAsync();
            await ReplaceAsync();
            var second = await Rig.Store.CreateAsync(
                _source,
                ScimUniquePolicyValues.MismatchedReferences.Original,
                Links($"https://example.test/{_mount}/Assets/a%3Ab", null),
                TestCancellationToken);

            _secondId = IdOf(second);
        }

        internal async Task ArrangeEquivalentRemovedAsync()
        {
            await ArrangeEquivalentAsync();
            _ = await Record.ExceptionAsync(ActivateAsync);
            var id = _secondId ?? throw new InvalidOperationException("No equivalent link was created.");
            await Rig.Store.DeleteAsync(
                _source,
                ScimUniquePolicyValues.MismatchedReferences.Original,
                id,
                null,
                TestCancellationToken);
        }

        internal async Task ArrangeActivatedAsync()
        {
            await ArrangeEquivalentRemovedAsync();
            await ActivateAsync();
        }

        private static ScimResourceInput Links(
            string reference,
            string? label
        ) => ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                label is null
                    ? new Dictionary<string, object>
                    {
                        ["schemas"] = new[] { ScimUniquePolicyValues.Schema },
                        ["links"] = new[] { new Dictionary<string, string> { ["$ref"] = reference } },
                    }
                    : new Dictionary<string, object>
                    {
                        ["schemas"] = new[] { ScimUniquePolicyValues.Schema },
                        ["label"] = label,
                        ["links"] = new[] { new Dictionary<string, string> { ["$ref"] = reference } },
                    }),
            ScimUniquePolicyValues.MismatchedReferences.Original);
    }

    /// <summary>The stored sort key and sort bucket of a reference.</summary>
    private sealed record ReferenceSort(
        string? Key,
        long Bucket
    );
}
