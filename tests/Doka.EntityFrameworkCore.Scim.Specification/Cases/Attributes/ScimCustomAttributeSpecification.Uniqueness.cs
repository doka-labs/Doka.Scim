using System.Text.Json.Nodes;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimCustomAttributeSpecification<TServer>
{
    // WHY: Activating uniqueness while an independent writer with the old descriptor creates a duplicate is one
    // concurrency scenario; the contract is that at most one of them succeeds, that a won activation rejects later
    // duplicates and that a lost activation succeeds once the conflicting duplicate is resolved.
    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ActivateAttributeUniquenessAsync_RacingAWriterWithTheOldDescriptor_SerializesWithTheWriter(
        int databaseLevel,
        int efLevel,
        bool sealedValues
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var gate = new ScimDecisionGate(
            command => command.Contains("ScimJournalInventories", StringComparison.Ordinal)
                && ScimDecisionGate.IsLockingRead(command),
            command => command.Contains(ScimUniquePolicy.TableSuffix, StringComparison.Ordinal));

        await using var store = await CreateStoreAsync(
            databaseLevel,
            efLevel,
            services =>
            {
                if (sealedValues)
                {
                    AddProtection(services);
                    services.AddSingleton<IScimPrivateUniquenessAuthority>(new Authority());
                }
            },
            [gate],
            cancellationToken);

        var race = new ActivationRace(store, sealedValues, gate);
        await race.CreateAsync(race.Old, cancellationToken);

        // Act
        var results = await race.RunAsync(cancellationToken);
        var settlement = await race.SettleAsync(results[0], cancellationToken);

        // Assert
        Assert.DoesNotContain(results, result => result is not (200 or 503 or 409 or ActivationRace.LockFailure));
        Assert.False(results.SequenceEqual([200, 200]));
        Assert.All(race.Imported, imported => Assert.Equal(1, imported));
        await using var verification = store.Services.CreateAsyncScope();
        var db = verification.ServiceProvider.GetRequiredService<Host>();
        var claims = await db
            .Set<ScimAttributeClaim>()
            .CountAsync(cancellationToken);

        Assert.Contains(
            DescribeSettlement(results[0], settlement, claims),
            ScimCustomAttributeValues.SettlementOutcomes);

        Assert.Equal(
            0,
            await db
                .Set<ScimAttributeRecord>()
                .CountAsync(row => row.AttributePath == "label" && sealedValues, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ActivateAttributeUniquenessAsync_GlobalReferenceWithoutCatalogs_IsUnavailableAndClaimsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var references = await ArrangeGlobalReferencesAsync(databaseLevel, efLevel, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => references.Store.ActivateAttributeUniquenessAsync(
            ScimCustomAttributeValues.GlobalReferences.One,
            references.Catalog,
            ScimCustomAttributeValues.GlobalReferences.Old.BaseSchema,
            "link",
            (_, _, _, _) => true,
            cancellationToken));

        // Assert
        var unavailable = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(503, unavailable.Status);
        Assert.Null(unavailable.ScimType);
        Assert.Equal(
            0,
            await references
                .Db
                .Set<ScimUniquePolicy>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            0,
            await references
                .Db
                .Set<ScimAttributeClaim>()
                .CountAsync(cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ActivateAttributeUniquenessAsync_GlobalReferenceWithVerifiedCatalogs_ClaimsBothInventories(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var references = await ArrangeGlobalReferencesAsync(databaseLevel, efLevel, cancellationToken);

        // Act
        var activated = await references.ActivateWithCatalogsAsync(cancellationToken);

        // Assert
        Assert.Equal(2, activated);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_GlobalReferenceClaimedInAnotherInventory_IsRejectedWithoutPlainAttributeRows(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var references = await ArrangeGlobalReferencesAsync(databaseLevel, efLevel, cancellationToken);
        await references.ActivateWithCatalogsAsync(cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => references.Store.CreateAsync(
            ScimCustomAttributeValues.GlobalReferences.One,
            ScimCustomAttributeValues.GlobalReferences.Upgraded,
            GlobalReferences.Input(ScimCustomAttributeValues.GlobalReferences.Upgraded, "https://records.example/b"),
            cancellationToken));

        // Assert
        Assert.Equal(
            "uniqueness",
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);

        Assert.Equal(
            0,
            await references
                .Db
                .Set<ScimAttributeRecord>()
                .CountAsync(row => row.AttributePath == "link", cancellationToken));
    }

    private async Task<GlobalReferences> ArrangeGlobalReferencesAsync(
        int databaseLevel,
        int efLevel,
        CancellationToken cancellationToken
    )
    {
        var store = await CreateStoreAsync(
            databaseLevel,
            efLevel,
            services =>
            {
                AddProtection(services);
                services.AddSingleton<IScimPrivateUniquenessAuthority>(new Authority());
            },
            cancellationToken);

        var references = new GlobalReferences(store);
        try
        {
            await references.Store.CreateAsync(
                ScimCustomAttributeValues.GlobalReferences.One,
                ScimCustomAttributeValues.GlobalReferences.Old,
                GlobalReferences.Input(ScimCustomAttributeValues.GlobalReferences.Old, "https://records.example/a"),
                cancellationToken);

            await references.Store.CreateAsync(
                ScimCustomAttributeValues.GlobalReferences.Two,
                ScimCustomAttributeValues.GlobalReferences.Old,
                GlobalReferences.Input(ScimCustomAttributeValues.GlobalReferences.Old, "https://records.example/b"),
                cancellationToken);
        }
        catch
        {
            await references.DisposeAsync();

            throw;
        }

        return references;
    }

    /// <summary>
    /// Names the winner of the activation race and the facts that must hold for it: an activation that won has one
    /// record, rejects the duplicate for uniqueness and keeps one claim; a writer that won leaves no policy, ends a
    /// second record in a conflict and activates once.
    /// </summary>

    // WHY: The race has two legal winners; the description lets the case compare the run with both outcomes at once.
    private static string DescribeSettlement(
        int activation,
        Settlement settlement,
        int claims
    )
    {
        if (activation == 200)
        {
            var duplicate = (settlement.Duplicate as ScimProtocolException)?.ScimType;
            return $"activation;records={settlement.RecordsBefore};duplicate={duplicate};claims={claims}";
        }

        var conflict = settlement.RecordsBefore == 2
            ? settlement.Conflict
            : 409;

        return $"writer;policies={settlement.PoliciesBefore};conflict={conflict};activated={settlement.Activated}";
    }

    /// <summary>Two inventories whose private external link becomes globally unique.</summary>
    private protected sealed class GlobalReferences : IAsyncDisposable
    {
        private readonly StoreHost _host;

        private readonly AsyncServiceScope _session;

        public GlobalReferences(
            StoreHost host
        )
        {
            _host = host;
            _session = host.Services.CreateAsyncScope();
            Db = _session.ServiceProvider.GetRequiredService<Host>();
            Store = _session.ServiceProvider.GetRequiredService<EfScimStore<Host>>();
        }

        public Host Db { get; }

        public EfScimStore<Host> Store { get; }

        public ScimResourceCatalog Catalog { get; } = new([ScimCustomAttributeValues.GlobalReferences.Upgraded]);

        public async ValueTask DisposeAsync()
        {
            await _session.DisposeAsync();
            await _host.DisposeAsync();
        }

        public static ScimResourceInput Input(
            ScimResourceTypeDefinition type,
            string uri
        ) => ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new JsonObject
                {
                    ["schemas"] = new JsonArray(type.BaseSchema.Id),
                    ["link"] = uri,
                }),
            type);

        public Task<int> ActivateWithCatalogsAsync(
            CancellationToken cancellationToken
        ) => Store.ActivateAttributeUniquenessAsync(
            ScimCustomAttributeValues.GlobalReferences.One,
            Catalog,
            ScimCustomAttributeValues.GlobalReferences.Old.BaseSchema,
            "link",
            (_, _, _, _) => true,
            (tenant, source) => (tenant, source) switch
            {
                ("tenant", "one") => ScimCustomAttributeValues.GlobalReferences.One.ReferenceTypes,
                ("tenant", "two") => ScimCustomAttributeValues.GlobalReferences.Two.ReferenceTypes,
                _ => throw new InvalidOperationException(),
            },
            cancellationToken);
    }

    /// <summary>
    ///     Runs one uniqueness activation against one independent writer and settles the outcome the race left.
    /// </summary>
    private protected sealed class ActivationRace
    {
        // WHY: An engine may end one of the two competing transactions itself, with a deadlock or an expired lock
        // wait; that outcome has no HTTP status, so it gets a value of its own.
        public const int LockFailure = 0;

        private readonly ScimResourceCatalog _catalog;

        private readonly ScimDecisionGate _gate;
        private readonly ConcurrentQueue<int> _imported = new();
        private readonly StoreHost _store;

        private int _checks;

        public ActivationRace(
            StoreHost store,
            bool sealedValues,
            ScimDecisionGate gate
        )
        {
            _store = store;
            _gate = gate;
            Old = ScimCustomAttributeValues.GlobalReferences.Asset(ScimUniqueness.None, sealedValues);
            Updated = ScimCustomAttributeValues.GlobalReferences.Asset(ScimUniqueness.Server, sealedValues);
            _catalog = new ScimResourceCatalog([Updated]);
        }

        public ScimResourceTypeDefinition Old { get; }

        /// <summary>Gets what every completed activation attempt reported as imported.</summary>

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        public int[] Imported => _imported.ToArray();

        private ScimResourceTypeDefinition Updated { get; }

        public async Task<int[]> RunAsync(
            CancellationToken cancellationToken
        )
        {
            var snapshot = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            // WHY: The activation waits after its scan until the writer reaches its decision: either the writer
            // waits on the inventory lock, or it has already read the policies without one. The writer therefore
            // decides either after the activation commits or on the state before it, never by timing.
            var activation = Task.Run(
                () => TryAsync(
                    async attemptCancellationToken =>
                    {
                        var imported = await ActivateAsync(
                            (_, _, _, _) =>
                            {
                                if (Interlocked.Increment(ref _checks) == 2)
                                {
                                    snapshot.TrySetResult();
                                    _gate
                                        .Reached
                                        .WaitAsync(attemptCancellationToken)
                                        .GetAwaiter()
                                        .GetResult();
                                }

                                return true;
                            },
                            attemptCancellationToken);

                        _imported.Enqueue(imported);
                    },
                    cancellationToken),
                cancellationToken);

            await snapshot.Task.WaitAsync(cancellationToken);
            var write = Task.Run(
                () => TryAsync(
                    attemptCancellationToken =>
                    {
                        _gate.Arm(_store.HasLockingReads);

                        return CreateAsync(Old, attemptCancellationToken);
                    },
                    cancellationToken),
                cancellationToken);

            return await Task.WhenAll(activation, write);
        }

        public async Task<Settlement> SettleAsync(
            int activationResult,
            CancellationToken cancellationToken
        )
        {
            await using var followup = _store.Services.CreateAsyncScope();
            var db = followup.ServiceProvider.GetRequiredService<Host>();
            var ids = await db
                .Set<ScimResourceRecord>()
                .Select(row => row.Id)
                .ToListAsync(cancellationToken);

            if (activationResult == 200)
            {
                var duplicate = await Record.ExceptionAsync(() => CreateAsync(Updated, cancellationToken));

                return new Settlement(ids.Count, 0, duplicate, null, null);
            }

            var policies = await db
                .Set<ScimUniquePolicy>()
                .CountAsync(cancellationToken);

            var issuer = followup.ServiceProvider.GetRequiredService<EfScimStore<Host>>();
            int? conflict = null;
            if (ids.Count == 2)
            {
                conflict = await TryAsync(ActivateUncheckedAsync, cancellationToken);
                await issuer.DeleteAsync(
                    ScimCustomAttributeValues.ActivationRace.Scope,
                    Old,
                    ids[1],
                    null,
                    cancellationToken);
            }

            var activated = await ActivateUncheckedAsync(cancellationToken);

            return new Settlement(ids.Count, policies, null, conflict, activated);
        }

        public async Task CreateAsync(
            ScimResourceTypeDefinition type,
            CancellationToken cancellationToken
        )
        {
            await using var request = _store.Services.CreateAsyncScope();
            var input = ScimResourceInputValidator.Parse(
                """{"schemas":["urn:example:Asset"],"label":"Alpha"}"""u8.ToArray(),
                type);

            await request
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .CreateAsync(ScimCustomAttributeValues.ActivationRace.Scope, type, input, cancellationToken);
        }

        private Task<int> ActivateUncheckedAsync(
            CancellationToken cancellationToken
        ) => ActivateAsync((_, _, _, _) => true, cancellationToken);

        private async Task<int> ActivateAsync(
            Func<ScimProvisioningScope, string, string, ScimUniqueness, bool> check,
            CancellationToken cancellationToken
        )
        {
            await using var view = _store.Services.CreateAsyncScope();

            return await view
                .ServiceProvider
                .GetRequiredService<EfScimStore<Host>>()
                .ActivateAttributeUniquenessAsync(
                    ScimCustomAttributeValues.ActivationRace.Scope,
                    _catalog,
                    Old.BaseSchema,
                    "label",
                    check,
                    cancellationToken);
        }

        private async Task<int> TryAsync(
            Func<CancellationToken, Task> action,
            CancellationToken cancellationToken
        )
        {
            try
            {
                await action(cancellationToken);

                return 200;
            }
            catch (ScimProtocolException error)
            {
                return error.Status;
            }
            catch (Exception error) when (_store.IsLockFailure(error.GetBaseException()))
            {
                return LockFailure;
            }
        }
    }

    private protected sealed record Settlement(
        int RecordsBefore,
        int PoliciesBefore,
        Exception? Duplicate,
        int? Conflict,
        int? Activated
    );
}
