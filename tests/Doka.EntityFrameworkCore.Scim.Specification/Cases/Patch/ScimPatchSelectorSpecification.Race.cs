namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimPatchSelectorSpecification<TServer>
{
    private const string PreconditionDetail = "A request precondition was not met.";

    /// <summary>Opens a selector race on a new database of the engine of the test application.</summary>
    protected async Task<SelectorRace> StartSelectorRaceAsync(
        int databaseLevel,
        int efLevel,
        CancellationToken cancellationToken
    )
    {
        var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        try
        {
            return await SelectorRace.StartAsync(database, cancellationToken);
        }
        catch
        {
            await database.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// Two selector writes on the same stored list. The removal of the first value, which shifts the others, is held
    /// before it saves; the replacement of the last value starts behind it and waits on the row of the resource. The
    /// removal goes on once the replacement waits, so the replacement always works on the committed removal.
    /// </summary>
    protected sealed class SelectorRace : IAsyncDisposable
    {
        internal const string Precondition = PreconditionDetail;

        private readonly CancellationToken _cancellationToken;

        private readonly ScimTestDatabase _database;
        private readonly Site _site;
        private Evidence? _before;
        private Evidence? _raced;
        private string? _version;

        private SelectorRace(
            ScimTestDatabase database,
            Site site,
            CancellationToken cancellationToken
        )
        {
            _database = database;
            _site = site;
            _cancellationToken = cancellationToken;
        }

        /// <summary>The statuses of the removal and of the replacement.</summary>
        internal HttpStatusCode[] Statuses { get; private set; } = [];

        /// <summary>The body the replacement returned.</summary>
        internal JsonElement ReplacementBody { get; private set; }

        private Evidence Before => _before ?? throw new InvalidOperationException("The race has not run.");

        private Evidence Raced => _raced ?? throw new InvalidOperationException("The race has not run.");

        /// <summary>The stored codes after the race.</summary>
        internal string?[] RacedCodes => Codes(Raced);

        /// <summary>The journal entries and outbox messages the race added, and whether the version changed.</summary>
        internal (int Journal, int Outbox, bool NewVersion) RaceWrites => Writes(Before, Raced);

        /// <summary>
        /// The stored subject right after the race: body, version, journal entries and outbox messages.
        /// </summary>
        internal (string Body, string? Version, int Journal, int Outbox) RacedState
            => (Raced.Body, Raced.Version, Raced.Journal, Raced.Outbox);

        public async ValueTask DisposeAsync()
        {
            await _site.DisposeAsync();
            await _database.DisposeAsync();
        }

        internal static async Task<SelectorRace> StartAsync(
            ScimTestDatabase database,
            CancellationToken cancellationToken
        ) => new(database, await Site.StartAsync(database, cancellationToken), cancellationToken);

        /// <summary>Runs both writes, conditional on the version both loaded or not.</summary>
        internal async Task RaceAsync(
            bool conditional
        )
        {
            _before = await _site.ReadAsync(_cancellationToken);
            _version = new Dictionary<bool, string?>
            {
                [false] = null,
                [true] = _before.Version,
            }[conditional];

            _site.Saves.Arm();
            var removing = _site.SendAsync(
                HttpMethod.Patch,
                ScimPatchSelectorValues.SelectorRace.Removal,
                _version,
                _cancellationToken);

            await _site.Saves.Entered.WaitAsync(_cancellationToken);
            var replacing = _site.SendAsync(
                HttpMethod.Patch,
                ScimPatchSelectorValues.SelectorRace.Replacement,
                _version,
                _cancellationToken);

            await using (var observer = _site.CreateScope())
            {
                await ScimLockWait.BlockedOrDoneAsync(
                    observer.ServiceProvider.GetRequiredService<Host>(),
                    replacing,
                    _cancellationToken);
            }

            _site.Saves.Release();
            var removed = await removing;
            var replaced = await replacing;
            _raced = await _site.ReadAsync(_cancellationToken);
            Statuses = [removed.Status, replaced.Status];
            ReplacementBody = replaced.Body;
        }

        /// <summary>Repeats the replacement under the version of the race.</summary>
        internal Task<(HttpStatusCode Status, JsonElement Body)> RepeatReplacementAsync() => _site.SendAsync(
            HttpMethod.Patch,
            ScimPatchSelectorValues.SelectorRace.Replacement,
            _version,
            _cancellationToken);

        internal async Task<(string Body, string? Version, int Journal, int Outbox)> ReadStateAsync()
        {
            var current = await _site.ReadAsync(_cancellationToken);

            return (current.Body, current.Version, current.Journal, current.Outbox);
        }

        /// <summary>The body status, the SCIM error type and the detail of an error body.</summary>
        internal static (string? Status, string? ScimType, string? Detail) ErrorOf(
            JsonElement error
        )
        {
            var scimType = error.TryGetProperty("scimType", out var type)
                ? type.GetString()
                : null;

            return (error
                .GetProperty("status")
                .GetString(), scimType, error
                .GetProperty("detail")
                .GetString());
        }

        private static string?[] Codes(
            Evidence evidence
        )
        {
            using var stored = JsonDocument.Parse(evidence.Body);
            var codes = Attribute(stored.RootElement, "codes")
                ?? throw new InvalidOperationException("The subject has no codes.");

            using var list = JsonDocument.Parse(codes);

            return list
                .RootElement
                .EnumerateArray()
                .Select(code => code.GetString())

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();
        }

        private static (int Journal, int Outbox, bool NewVersion) Writes(
            Evidence before,
            Evidence after
        ) => (after.Journal - before.Journal, after.Outbox - before.Outbox, after.Version != before.Version);
    }

    /// <summary>
    /// Holds the next save after it was armed until the test releases it, either before it writes or after it wrote
    /// its rows inside the still open transaction of the write.
    /// </summary>
    private sealed class SaveGate : SaveChangesInterceptor
    {
        private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private volatile bool _afterWrite;
        private volatile bool _armed;
        private int _saves;

        internal Task Entered => _entered.Task;

        internal void Arm() => _armed = true;

        internal void ArmAfterWrite()
        {
            _afterWrite = true;
            _armed = true;
        }

        internal void Release() => _release.TrySetResult();

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (!_afterWrite)
            {
                await HoldAsync(cancellationToken);
            }

            return result;
        }

        public override async ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData eventData,
            int result,
            CancellationToken cancellationToken = default
        )
        {
            if (_afterWrite)
            {
                await HoldAsync(cancellationToken);
            }

            return result;
        }

        private async Task HoldAsync(
            CancellationToken cancellationToken
        )
        {
            if (_armed && Interlocked.Increment(ref _saves) == 1)
            {
                _entered.TrySetResult();
                await _release.Task.WaitAsync(cancellationToken);
            }
        }
    }
}
