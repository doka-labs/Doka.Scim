namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimUniquePolicySpecification<TServer>
{
    private const string TagSchema = "urn:example:Asset.tags";

    [Theory]
    [DatabaseLines]
    public async Task ActivateAttributeUniquenessAsync_CancelledDuringAnExtensionBackfill_ThrowsWithoutClaimsOrPolicy(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var tags = await TagBackfill.StartAsync(Server, databaseLevel, efLevel);

        // Act
        var error = await Record.ExceptionAsync(tags.CancelDuringBackfillAsync);

        // Assert
        Assert.IsType<OperationCanceledException>(error, exactMatch: false);
        Assert.Equal(0, await tags.Rig.CountClaimsAsync(TestCancellationToken));
        Assert.Equal(0, await tags.Rig.CountPoliciesAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ActivateAttributeUniquenessAsync_RetryAfterACancelledBackfill_ClaimsEveryTagInTwoReads(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var tags = await TagBackfill.StartAsync(Server, databaseLevel, efLevel);
        _ = await Record.ExceptionAsync(tags.CancelDuringBackfillAsync);
        tags.Observer.Reads.Clear();

        // Act
        var claimed = await tags.ActivateAsync();

        // Assert
        Assert.Equal(129, claimed);
        var attributes = "FROM " + tags.Rig.Quote("ScimUniqueAttributes");
        Assert.Equal(2, tags.Observer.Reads.Count(sql => sql.Contains(attributes, StringComparison.Ordinal)));
    }

    [Theory]
    [DatabaseLines]
    public async Task ActivateAttributeUniquenessAsync_RetriedAfterACancelledBackfill_KeepsTheJournalAndTheRevision(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var tags = await TagBackfill.StartAsync(Server, databaseLevel, efLevel);
        _ = await Record.ExceptionAsync(tags.CancelDuringBackfillAsync);

        // Act
        await tags.ActivateAsync();

        // Assert
        Assert.Equal(1, await tags.Rig.CountJournalAsync(TestCancellationToken));
        Assert.Equal(
            1,
            (await tags
                .Rig
                .Db
                .Set<ScimResourceRecord>()
                .SingleAsync(TestCancellationToken)).Revision);

        await using var verify = new Host(tags.Rig.Options);
        Assert.Equal(
            129,
            await verify
                .Set<ScimAttributeClaim>()
                .CountAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_TagDifferingOnlyInCaseInTheSameInventoryAfterTheBackfill_Returns409Uniqueness(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var tags = await TagBackfill.StartAsync(Server, databaseLevel, efLevel);
        await tags.ArrangeBackfilledAfterACancellationAsync();
        await using var verify = new Host(tags.Rig.Options);

        // Act
        var error = await Record.ExceptionAsync(() => CreateStore(verify)
            .CreateAsync(ScimUniquePolicyValues.Main, tags.Candidate, tags.Duplicate, TestCancellationToken));

        // Assert
        var conflict = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(409, conflict.Status);
        Assert.Equal("uniqueness", conflict.ScimType);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_SameTagInAnotherInventoryAfterTheBackfill_ClaimsItThere(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var tags = await TagBackfill.StartAsync(Server, databaseLevel, efLevel);
        await tags.ArrangeBackfilledAfterACancellationAsync();
        await using var verify = new Host(tags.Rig.Options);
        var live = CreateStore(verify);
        _ = await Record.ExceptionAsync(() => live.CreateAsync(
            ScimUniquePolicyValues.Main,
            tags.Candidate,
            tags.Duplicate,
            TestCancellationToken));

        // Act
        await live.CreateAsync(ScimUniquePolicyValues.Other, tags.Candidate, tags.Duplicate, TestCancellationToken);

        // Assert
        Assert.Equal(
            130,
            await verify
                .Set<ScimAttributeClaim>()
                .CountAsync(TestCancellationToken));

        Assert.Equal(
            2,
            await verify
                .Set<ScimResourceRecord>()
                .CountAsync(TestCancellationToken));

        Assert.Equal(
            2,
            await verify
                .Set<ScimJournalEntry>()
                .CountAsync(TestCancellationToken));
    }

    /// <summary>
    /// An asset with 129 tags in an extension before the tag value becomes unique; a query observer records every
    /// statement of the store context.
    /// </summary>
    private sealed class TagBackfill : IAsyncDisposable
    {
        private TagBackfill(
            UniqueStore rig,
            ScimQueryObserver observer
        )
        {
            Rig = rig;
            Observer = observer;
        }

        internal UniqueStore Rig { get; }

        internal ScimQueryObserver Observer { get; }

        private ScimResourceTypeDefinition Source { get; } = AssetWithTags(ScimUniqueness.None);

        internal ScimResourceTypeDefinition Candidate { get; } = AssetWithTags(ScimUniqueness.Server);

        /// <summary>Gets a new asset whose single tag differs from the last stored one only in case.</summary>
        internal ScimResourceInput Duplicate => ScimResourceInputValidator.Parse(
            """
                {"schemas":["urn:example:Asset","urn:example:Asset.tags"],
                 "urn:example:Asset.tags":{"items":[{"value":"TAG-129"}]}}
                """u8.ToArray(),
            Candidate);

        public ValueTask DisposeAsync() => Rig.DisposeAsync();

        internal static async Task<TagBackfill> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel
        )
        {
            var observer = new ScimQueryObserver();
            var tags = new TagBackfill(
                await UniqueStore.StartAsync(server, databaseLevel, efLevel, interceptor: observer),
                observer);

            var body = new Dictionary<string, object>
            {
                ["schemas"] = new[] { ScimUniquePolicyValues.Schema, TagSchema },
                [TagSchema] = new
                {
                    items = Enumerable
                        .Range(1, 129)
                        .Select(value => new { value = $"tag-{value}" }),
                },
            };

            var data = ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(body), tags.Source);
            await tags.Rig.Store.CreateAsync(ScimUniquePolicyValues.Main, tags.Source, data, TestCancellationToken);

            return tags;
        }

        internal Task<int> ActivateAsync() => Rig.Store.ActivateAttributeUniquenessAsync(
            ScimUniquePolicyValues.Main,
            new ScimResourceCatalog([Candidate]),
            Source.Extensions.Single()
                .Schema,
            "items.value",
            (_, _, _, _) => true,
            TestCancellationToken);

        /// <summary>Starts the backfill and cancels it while the grant is checked for the second time.</summary>
        internal async Task<int> CancelDuringBackfillAsync()
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestCancellationToken);
            var checks = 0;

            return await Rig.Store.ActivateAttributeUniquenessAsync(
                ScimUniquePolicyValues.Main,
                new ScimResourceCatalog([Candidate]),
                Source.Extensions.Single()
                    .Schema,
                "items.value",
                (_, _, _, _) =>
                {
                    if (++checks == 2)
                    {
                        // WHY: The grant runs inside the awaited activation, while stop is still alive.
                        // ReSharper disable once AccessToDisposedClosure
                        stop.Cancel();
                    }

                    return true;
                },
                stop.Token);
        }

        internal async Task ArrangeBackfilledAfterACancellationAsync()
        {
            _ = await Record.ExceptionAsync(CancelDuringBackfillAsync);
            await ActivateAsync();
        }

        private static ScimResourceTypeDefinition AssetWithTags(
            ScimUniqueness mode
        ) => new(
            "Asset",
            "/Assets",
            new ScimSchemaDefinition(
                ScimUniquePolicyValues.Schema,
                "Asset",
                [new ScimAttributeDefinition("label", ScimAttributeType.Text)]),
            [
                new ScimSchemaExtension(
                    new ScimSchemaDefinition(
                        TagSchema,
                        "Tags",
                        [
                            new ScimAttributeDefinition(
                                "items",
                                ScimAttributeType.Complex,
                                multiValued: true,
                                subAttributes:
                                [new ScimAttributeDefinition("value", ScimAttributeType.Text, uniqueness: mode)]),
                        ]),
                    false),
            ]);
    }
}
