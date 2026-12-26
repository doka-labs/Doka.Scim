using Doka.AspNetCore.Scim.Events;
using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    /// <summary>A clock that starts at a fixed instant and moves only when the case advances it.</summary>
    private sealed class Clock : TimeProvider
    {
        private static readonly DateTimeOffset s_start = new(
            2026,
            1,
            2,
            3,
            4,
            5,
            TimeSpan.Zero);

        private readonly ConcurrentQueue<ClockTimer> _timers = new();
        private long _offset;

        internal void Advance(
            TimeSpan by
        ) => Interlocked.Add(ref _offset, by.Ticks);

        public override DateTimeOffset GetUtcNow() => s_start.AddTicks(Interlocked.Read(ref _offset));

        /// <summary>Lets every timer of the clock fire now instead of after its due time.</summary>
        internal void ExpireTimers()
        {
            foreach (var timer in _timers)
            {
                timer.Change(TimeSpan.Zero, Timeout.InfiniteTimeSpan);
            }
        }

        /// <summary>Advances the clock and runs every timer that falls due by then, before it returns.</summary>
        internal void Elapse(
            TimeSpan by
        )
        {
            Advance(by);
            var now = GetUtcNow();
            foreach (var timer in _timers)
            {
                timer.RunIfDue(now);
            }
        }

        public override ITimer CreateTimer(
            TimerCallback callback,
            object? state,
            TimeSpan dueTime,
            TimeSpan period
        )
        {
            var timer = new ClockTimer(
                this,
                base.CreateTimer(callback, state, PlatformDueTime(dueTime, period), period),
                callback,
                state);

            timer.Schedule(dueTime);
            _timers.Enqueue(timer);

            return timer;
        }

        // WHY: A single deadline of a second or more belongs to the case, so that a busy machine does not end an
        // attempt. The intervals of the workers and the short waits of the polls run in real time.
        private static TimeSpan PlatformDueTime(
            TimeSpan dueTime,
            TimeSpan period
        ) => dueTime >= TimeSpan.FromSeconds(1) && period == Timeout.InfiniteTimeSpan
            ? Timeout.InfiniteTimeSpan
            : dueTime;

        /// <summary>A timer of the platform that also knows when it falls due on the clock of the case.</summary>
        private sealed class ClockTimer : ITimer
        {
            private readonly TimerCallback _callback;
            private readonly Clock _clock;
            private readonly ITimer _platform;
            private readonly object? _state;
            private long _due = long.MaxValue;

            internal ClockTimer(
                Clock clock,
                ITimer platform,
                TimerCallback callback,
                object? state
            )
            {
                _clock = clock;
                _platform = platform;
                _callback = callback;
                _state = state;
            }

            public bool Change(
                TimeSpan dueTime,
                TimeSpan period
            )
            {
                Schedule(dueTime);

                return _platform.Change(PlatformDueTime(dueTime, period), period);
            }

            public void Dispose()
            {
                Interlocked.Exchange(ref _due, long.MaxValue);
                _platform.Dispose();
            }

            public ValueTask DisposeAsync()
            {
                Interlocked.Exchange(ref _due, long.MaxValue);

                return _platform.DisposeAsync();
            }

            internal void Schedule(
                TimeSpan dueTime
            ) => Interlocked.Exchange(
                ref _due,
                dueTime == Timeout.InfiniteTimeSpan
                    ? long.MaxValue
                    : _clock.GetUtcNow()
                        .UtcTicks
                    + dueTime.Ticks);

            internal void RunIfDue(
                DateTimeOffset now
            )
            {
                if (Interlocked.Read(ref _due) <= now.UtcTicks
                    && Interlocked.Exchange(ref _due, long.MaxValue) != long.MaxValue)
                {
                    _callback(_state);
                }
            }
        }
    }

    private sealed class Host : DbContext
    {
        public Host(
            DbContextOptions<Host> options
        ) : base(options) { }

        internal DbSet<AppliedEvent> Applied => Set<AppliedEvent>();

        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        ) => modelBuilder
            .Entity<AppliedEvent>()
            .HasKey(row => row.Id);
    }

    private sealed class AppliedEvent
    {
        public required string Id { get; init; }
    }

    private sealed class Authority : IScimSetFeedAuthority, IScimPublicationSubscriptions,
        IScimPublicationCorrectionAuthority, IScimPushFeedDirectory, IScimResourceMapping<Host>
    {
        private readonly SecurityKey _key;

        public Authority(
            SecurityKey key
        )
        {
            _key = key;
        }

        /// <summary>Gets or sets a rule that withdraws the grant of a feed for an operation.</summary>
        internal Func<string, ScimSetFeedOperation, bool>? Withdrawn { get; set; }

        /// <summary>Gets or sets a change of the feed keys that every later grant carries.</summary>
        internal Func<ScimSetFeed, ScimSetFeed>? Rebind { get; set; }

        /// <summary>Gets or sets the step that runs before each authorization of a transmission.</summary>
        internal Action? ResolvingTransmission { get; set; }

        internal Func<HttpContext, Task>? PollHandler { get; set; }
        internal Func<HttpContext, Task>? PushHandler { get; set; }
        internal TaskCompletionSource? ReceiveGrantResolved { get; set; }
        internal Func<string, ScimPushPolicy?>? PushPolicy { get; set; }
        internal bool CanSign { get; set; } = true;
        internal Func<string, CancellationToken, Task<ScimApplicationEffect?>>? EffectSource { get; set; }
        internal Func<JsonElement, ScimPushPrerequisites>? Prerequisites { get; set; }
        internal IReadOnlyList<ScimPublicationRecoveryFeed> Work { get; set; } = [];
        internal bool WorkFails { get; set; }
        internal IReadOnlyList<ScimPublicationRecoveryFeed> RecoveryWork { get; set; } = [];
        internal bool RecoveryWorkFails { get; set; }
        internal string? Correction { get; set; }

        internal bool CorrectionRequiresManualRelease { get; set; } = true;

        internal string? DisclosureRevision { get; set; }
        internal string Incarnation { get; set; } = "version1";
        internal Action? ResolvingRecovery { get; set; }
        internal Action? PollGrantCaptured { get; set; }
        internal Func<Host, CancellationToken, Task<ScimConfirmedLifecycle>>? ApplyLifecycle { get; set; }
        private ScimConfirmedLifecycle? ConfirmedLifecycle { get; set; }

        internal ScimSetEventPolicy? FullPolicy { get; set; }
        internal ScimSetEventPolicy? CombinedSubjects { get; set; }
        internal bool Strict { get; set; }
        internal bool CoupleCombinedActive { get; set; }
        internal Func<string, string, bool>? RecipientRead { get; set; }
        internal IReadOnlyList<string>? RelatedMembers { get; set; }

        internal Uri Endpoint
        {
            get => field ?? throw new InvalidOperationException("Endpoint is read before the scenario sets it.");
            set;
        }

        internal Uri? SubjectServiceBase { get; set; }
        internal ScimResourceTypeDefinition[]? SubjectTypes { get; set; }

        public Task<IReadOnlyList<ScimPublicationRecoveryFeed>> ActiveAsync(
            CancellationToken cancellationToken
        ) => RecoveryWorkFails
            ? Task.FromException<IReadOnlyList<ScimPublicationRecoveryFeed>>(
                new InvalidOperationException("The recovery directory is unavailable."))
            : Task.FromResult(RecoveryWork);

        public Task<ScimPublicationCorrection?> AuthorizeAsync(
            ScimSetFeedGrant feed,
            ScimPublicationBlock block,
            ClaimsPrincipal caller,
            bool manual,
            CancellationToken cancellationToken
        ) => Task.FromResult(
            Correction == block.Transaction
                ? new ScimPublicationCorrection(
                    "full-1",
                    "combined-2",
                    block.Transaction,
                    path => path == "displayName",
                    RequiresManualRelease: CorrectionRequiresManualRelease)
                : null);

        public async Task<IReadOnlyList<ScimPublicationTarget>> ResolveSubscriptionsAsync(
            ScimPublicationChange change,
            CancellationToken cancellationToken
        )
        {
            var actor = Principal(change.Scope.TenantId);
            var both = Assert.IsType<ScimSetFeedGrant>(
                await ResolveAsync(actor, "combined", ScimSetFeedOperation.Publish, cancellationToken),
                exactMatch: false);

            var full = Assert.IsType<ScimSetFeedGrant>(
                await ResolveAsync(actor, "full-only", ScimSetFeedOperation.Publish, cancellationToken),
                exactMatch: false);

            return
            [
                new ScimPublicationTarget(
                    both,
                    "combined-1",
                    _ => true,
                    (_, path) => path != "title",
                    _ => true,
                    ScimPublicationMode.FullWithNoticeFallback,
                    ConfirmedLifecycle: ConfirmedLifecycle,
                    CoupleActive: CoupleCombinedActive),
                new ScimPublicationTarget(
                    full,
                    "full-1",
                    _ => true,
                    (_, path) => path != "title",
                    _ => true,
                    ScimPublicationMode.Full,
                    Strict),
            ];
        }

        Task<IReadOnlyList<ScimPublicationRecoveryFeed>> IScimPushFeedDirectory.ActiveAsync(
            CancellationToken cancellationToken
        ) => WorkFails
            ? Task.FromException<IReadOnlyList<ScimPublicationRecoveryFeed>>(
                new InvalidOperationException("The push directory is unavailable."))
            : Task.FromResult(Work);

        public async Task StageAsync(
            Host context,
            ScimProvisioningScope scope,
            ScimResourceChange change,
            CancellationToken cancellationToken
        ) => ConfirmedLifecycle = ApplyLifecycle is null
            ? null
            : await ApplyLifecycle(context, cancellationToken);

        public Task<ScimSetFeedGrant?> ResolveAsync(
            ClaimsPrincipal caller,
            string feedId,
            ScimSetFeedOperation operation,
            CancellationToken cancellationToken
        )
        {
            if (operation == ScimSetFeedOperation.Transmit)
            {
                ResolvingTransmission?.Invoke();
            }

            if (feedId == "denied"
                || Withdrawn?.Invoke(feedId, operation) == true)
            {
                return Task.FromResult<ScimSetFeedGrant?>(null);
            }

            var tenant = Assert.IsType<string>(
                Assert.IsType<IIdentity>(caller.Identity, exactMatch: false)
                    .Name,
                exactMatch: false);

            var target = operation == ScimSetFeedOperation.Transmit
                ? "Push"
                : "Poll";

            if (operation == ScimSetFeedOperation.Recover)
            {
                ResolvingRecovery?.Invoke();
            }

            var revision = DisclosureRevision;
            var incarnation = Incarnation;
            if (operation == ScimSetFeedOperation.Poll)
            {
                PollGrantCaptured?.Invoke();
            }

            if (operation == ScimSetFeedOperation.Receive)
            {
                ReceiveGrantResolved?.TrySetResult();
            }

            var feed = new ScimSetFeed(
                new ScimProvisioningScope(
                    tenant,
                    "source",
                    "actor",
                    serviceBase: SubjectServiceBase,
                    referenceTypes: SubjectTypes,
                    relatedIds: RelatedMembers,
                    canRead: RecipientRead),
                feedId,
                incarnation,
                "issuer",
                "audience",
                "receiver") { DisclosureRevision = revision };

            return Task.FromResult<ScimSetFeedGrant?>(
                new ScimSetFeedGrant(
                    Rebind?.Invoke(feed) ?? feed,
                    _key,
                    EventPolicy: feedId == "combined"
                        ? CombinedSubjects
                        : feedId == "full-only"
                            ? FullPolicy
                            : null,
                    PublisherCredentials: CanSign
                        ? new SigningCredentials(_key, SecurityAlgorithms.EcdsaSha256)
                        : null,
                    Peer: new ScimSetPeer(
                        new Uri(Endpoint, "/Events/" + feedId + "/" + target + Endpoint.Fragment),
                        (request, _) =>
                        {
                            request.Headers.Add("X-Test-Principal", tenant);
                            return Task.CompletedTask;
                        }),
                    PushPolicy: PushPolicy?.Invoke(feedId))
                {
                    ResolvePrerequisites = Prerequisites,
                    ReadConfirmedEffect = feedId == "account"
                        ? EffectSource
                        : null,
                });
        }

        internal static ClaimsPrincipal Principal(
            string tenant
        ) => new(new ClaimsIdentity([new Claim(ClaimTypes.Name, tenant)], "fixture"));
    }
}
