namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimUniquePolicySpecification<TServer>
{
    /// <summary>
    /// Assets of two sources, each with one link of its own, whose links are unique under the given mode once the
    /// rule was activated.
    /// </summary>
    private sealed class ActiveReferences : IAsyncDisposable
    {
        internal const int PageSize = 128;

        private readonly ScimResourceTypeDefinition _unique;
        private int _created;

        private ActiveReferences(
            UniqueStore rig,
            ReadProbe reads,
            ScimUniqueness mode,
            string mount
        )
        {
            Rig = rig;
            Reads = reads;
            _unique = ScimUniquePolicyValues.MismatchedReferences.LinkedAsset(mode);
            Main = Source("feed");
            Other = Source("other");

            ScimProvisioningScope Source(
                string name
            ) => new("tenant", name, "admin", serviceBase: new Uri($"https://example.test/{mount}/"));
        }

        internal UniqueStore Rig { get; }

        internal ReadProbe Reads { get; }

        internal ScimProvisioningScope Main { get; }

        internal ScimProvisioningScope Other { get; }

        public ValueTask DisposeAsync() => Rig.DisposeAsync();

        internal static async Task<ActiveReferences> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            ScimUniqueness mode,
            string mount = "v2"
        )
        {
            var reads = new ReadProbe();
            var rig = await UniqueStore.StartAsync(server, databaseLevel, efLevel, interceptor: reads);

            return new ActiveReferences(rig, reads, mode, mount);
        }

        /// <summary>Creates assets with one new link each; returns their identifiers.</summary>
        internal async Task<List<string>> CreateAsync(
            ScimProvisioningScope source,
            int count
        )
        {
            // WHY: The unique declaration is accepted before the rule is active and required afterwards.
            List<string> ids = [];
            for (var index = 0; index < count; index++)
            {
                ids.Add(await CreateAsync(source, $"Assets/item-{_created++}"));
            }

            return ids;
        }

        internal async Task<string> CreateAsync(
            ScimProvisioningScope source,
            params string[] references
        ) => IdOf(await Rig.Store.CreateAsync(source, _unique, Links(references), TestCancellationToken));

        internal Task<ScimResourceSnapshot> ReplaceAsync(
            EfScimStore<Host> store,
            string id
        ) => store.ReplaceAsync(Main, _unique, id, Links("Assets/moved"), null, TestCancellationToken);

        internal Task<int> ActivateAsync() => ActivateAsync((_, _, _, _) => true, TestCancellationToken);

        internal Task<int> ActivateAsync(
            Func<ScimProvisioningScope, string, string, ScimUniqueness, bool> authorize,
            CancellationToken cancellationToken
        ) => Rig.Store.ActivateAttributeUniquenessAsync(
            Main,
            new ScimResourceCatalog([_unique]),
            ScimUniquePolicyValues.MismatchedReferences.Original.BaseSchema,
            "links.$ref",
            authorize,
            cancellationToken);

        internal Task<int> ActivateAsync(
            Func<string, string, IEnumerable<ScimResourceTypeDefinition>> referenceTypes
        ) => Rig.Store.ActivateAttributeUniquenessAsync(
            Main,
            new ScimResourceCatalog([_unique]),
            ScimUniquePolicyValues.MismatchedReferences.Original.BaseSchema,
            "links.$ref",
            (_, _, _, _) => true,
            referenceTypes,
            TestCancellationToken);

        /// <summary>Repeats the activation; returns the number of its reads.</summary>
        internal async Task<int> CountReadsAsync()
        {
            var before = Reads.Count;
            await ActivateAsync();

            return Reads.Count - before;
        }

        /// <summary>Damages the asset of the source that a check in key order reaches last.</summary>
        internal async Task DamageLastAsync(
            ScimProvisioningScope source,
            string damage
        )
        {
            var owners = await Rig
                .Db
                .Set<ScimResourceRecord>()
                .Where(row => row.SourceId == source.SourceId)
                .OrderBy(row => row.StorageKey)
                .Select(row => row.StorageKey)
                .ToListAsync(TestCancellationToken);

            var last = owners[^1];
            var links = Rig
                .Db
                .Set<ScimAttributeRecord>()
                .Where(row => row.StorageKey == last && row.AttributePath == "links.$ref");

            var claims = Rig
                .Db
                .Set<ScimAttributeClaim>()
                .Where(row => row.StorageKey == last);

            var changed = damage switch
            {
                "match-key" => await links.ExecuteUpdateAsync(
                    setters => setters.SetProperty(row => row.ReferenceMatchKey, ScimIdentitySearchKeys.Match("other")),
                    TestCancellationToken),
                "sort-key" => await links.ExecuteUpdateAsync(
                    setters => setters.SetProperty(row => row.ScalarSortKey, ScimIdentitySearchKeys.Sort("other")),
                    TestCancellationToken),
                "sort-bucket" => await links.ExecuteUpdateAsync(
                    setters => setters.SetProperty(row => row.ScalarSortBucket, row => row.ScalarSortBucket + 1),
                    TestCancellationToken),
                "missing-claim" => await claims.ExecuteDeleteAsync(TestCancellationToken),
                "foreign-claim" => await claims.ExecuteUpdateAsync(
                    setters => setters.SetProperty(row => row.StorageKey, owners[0]),
                    TestCancellationToken),
                "invalid-link" => await links.ExecuteUpdateAsync(
                    setters => setters.SetProperty(row => row.ReferenceValue, "Users/123"),
                    TestCancellationToken),
                "copied-link" => await CopyLinkAsync(owners[0], links),
                _ => throw new ArgumentOutOfRangeException(nameof(damage)),
            };

            if (changed != 1)
            {
                throw new InvalidOperationException("The damage did not reach exactly one row.");
            }
        }

        /// <summary>Gives the links the value and the keys of the link of another asset.</summary>
        private async Task<int> CopyLinkAsync(
            string from,
            IQueryable<ScimAttributeRecord> links
        )
        {
            var original = await Rig
                .Db
                .Set<ScimAttributeRecord>()
                .AsNoTracking()
                .SingleAsync(row => row.StorageKey == from && row.AttributePath == "links.$ref", TestCancellationToken);

            return await links.ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(row => row.ReferenceValue, original.ReferenceValue)
                    .SetProperty(row => row.ReferenceMatchKey, original.ReferenceMatchKey)
                    .SetProperty(row => row.ScalarSortKey, original.ScalarSortKey)
                    .SetProperty(row => row.ScalarSortBucket, original.ScalarSortBucket),
                TestCancellationToken);
        }

        /// <summary>Reads everything a check must leave as it is.</summary>
        internal async Task<string> ReadStateAsync()
        {
            var claims = await Rig
                .Db
                .Set<ScimAttributeClaim>()
                .AsNoTracking()
                .OrderBy(row => row.Claim)
                .Select(row => row.Claim + "=" + row.StorageKey)
                .ToListAsync(TestCancellationToken);

            var links = await Rig
                .Db
                .Set<ScimAttributeRecord>()
                .AsNoTracking()
                .Where(row => row.AttributePath == "links.$ref")
                .OrderBy(row => row.StorageKey)
                .Select(row => new
                {
                    row.StorageKey,
                    row.ReferenceValue,
                    row.ReferenceMatchKey,
                    row.ScalarSortKey,
                    row.ScalarSortBucket,
                })
                .ToListAsync(TestCancellationToken);

            var revisions = await Rig
                .Db
                .Set<ScimResourceRecord>()
                .AsNoTracking()
                .OrderBy(row => row.StorageKey)
                .Select(row => new
                {
                    row.StorageKey,
                    row.Revision,
                    row.ModifiedUtcTicks,
                })
                .ToListAsync(TestCancellationToken);

            return JsonSerializer.Serialize(
                new
                {
                    claims,
                    links,
                    revisions,
                    Policies = await Rig.CountPoliciesAsync(TestCancellationToken),
                    Journal = await Rig.CountJournalAsync(TestCancellationToken),
                    Deliveries = await Rig
                        .Db
                        .Set<ScimDeliveryMessage>()
                        .CountAsync(TestCancellationToken),
                    SetDeliveries = await Rig
                        .Db
                        .Set<ScimSetDelivery>()
                        .CountAsync(TestCancellationToken),
                });
        }

        private static ScimResourceInput Links(
            params string[] references
        ) => ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new Dictionary<string, object>
                {
                    ["schemas"] = new[] { ScimUniquePolicyValues.Schema },
                    ["links"] = references
                        .Select(reference => new Dictionary<string, string> { ["$ref"] = reference })
                        .ToArray(),
                }),
            ScimUniquePolicyValues.MismatchedReferences.Original);
    }

    /// <summary>Counts the reads of a context and runs one step before the next read of a table.</summary>
    private sealed class ReadProbe : DbCommandInterceptor
    {
        private Func<Task>? _step;
        private string _table = string.Empty;

        internal int Count { get; private set; }

        internal void Before(
            string table,
            Func<Task> step
        )
        {
            _table = table;
            _step = step;
        }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            Count++;
            if (_step is { } step
                && command.CommandText.Contains(_table, StringComparison.Ordinal))
            {
                _step = null;
                await step();
            }

            return result;
        }
    }

    /// <summary>Tells when the first transaction of a context is about to start.</summary>
    private sealed class TransactionSignal : DbTransactionInterceptor
    {
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal Task Started => _started.Task;

        public override ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
            DbConnection connection,
            TransactionStartingEventData eventData,
            InterceptionResult<DbTransaction> result,
            CancellationToken cancellationToken = default
        )
        {
            _started.TrySetResult();

            return ValueTask.FromResult(result);
        }
    }
}
