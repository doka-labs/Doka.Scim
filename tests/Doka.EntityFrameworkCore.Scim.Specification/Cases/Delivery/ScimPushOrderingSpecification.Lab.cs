using Doka.Scim.Protocol.Events;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimPushOrderingSpecification<TServer>
{
    /// <summary>
    /// A feed with a user, a group that waits for the user and an independent device, pushed by two workers; a
    /// later disclosure revision of the feed is then polled, acknowledged and recovered. Each stage adds one step
    /// of that history to the database.
    /// </summary>
    private sealed class PushLab : IAsyncDisposable
    {
        internal const string Digest = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

        private readonly CancellationToken _cancellationToken;
        private readonly AsyncServiceScope _consumer;

        private readonly ScimAdapterHost _host;
        private readonly AsyncServiceScope _producer;

        private PushLab(
            ScimAdapterHost host,
            CancellationToken cancellationToken
        )
        {
            _host = host;
            _cancellationToken = cancellationToken;
            _producer = host.CreateScope();
            _consumer = host.CreateScope();
            _producer.ServiceProvider.GetRequiredService<ScimAdapterContext>()
                .ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;

            _consumer.ServiceProvider.GetRequiredService<ScimAdapterContext>()
                .ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTrackingWithIdentityResolution;

            Store = _producer.ServiceProvider.GetRequiredService<IScimSetStore>();
            FirstWorker = _producer.ServiceProvider.GetRequiredService<IScimPushStore>();
            SecondWorker = _consumer.ServiceProvider.GetRequiredService<IScimPushStore>();
            History = _consumer.ServiceProvider.GetRequiredService<IScimSetProcessingStore>();
        }

        internal IScimSetStore Store { get; }

        internal IScimPushStore FirstWorker { get; }

        internal IScimPushStore SecondWorker { get; }

        internal IScimSetProcessingStore History { get; }

        public async ValueTask DisposeAsync()
        {
            await _consumer.DisposeAsync();
            await _producer.DisposeAsync();
            await _host.DisposeAsync();
        }

        /// <summary>Starts the lab with the three items staged on the feed.</summary>
        internal static async Task<PushLab> StartAsync(
            ScimTestDatabase database,
            CancellationToken cancellationToken
        )
        {
            var lab = new PushLab(await ScimAdapterHost.StartAsync(database, cancellationToken), cancellationToken);
            foreach (var item in new[]
                {
                    ScimPushOrderingValues.PushLab.First,
                    ScimPushOrderingValues.PushLab.Dependent,
                    ScimPushOrderingValues.PushLab.Independent,
                })
            {
                await lab.Store.StageAsync(ScimPushOrderingValues.PushLab.Feed, false, item, Digest, cancellationToken);
            }

            return lab;
        }

        internal async Task<ScimPushAttempt> ArrangeActiveAsync() => await FirstWorker.BeginAsync(
                ScimPushOrderingValues.PushLab.Feed,
                ScimPushOrderingValues.PushLab.Policy,
                _cancellationToken)
            ?? throw new InvalidOperationException("The first worker started no item.");

        /// <summary>Fails the first item transiently with a retry that never becomes due during the run.</summary>
        internal async Task ArrangeTransientAsync()
        {
            var active = await ArrangeActiveAsync();
            await FirstWorker.FinishAsync(
                ScimPushOrderingValues.PushLab.Feed,
                ScimPushOrderingValues.PushLab.Policy,
                active,
                ScimPushResult.Transient,
                new DateTimeOffset(
                    2100,
                    1,
                    1,
                    0,
                    0,
                    0,
                    TimeSpan.Zero),
                _cancellationToken);
        }

        internal async Task ArrangeIndependentConfirmedAsync()
        {
            await ArrangeTransientAsync();
            var unrelated =
                await SecondWorker.BeginAsync(
                    ScimPushOrderingValues.PushLab.Feed,
                    ScimPushOrderingValues.PushLab.Regrouped,
                    _cancellationToken)
                ?? throw new InvalidOperationException("The regrouped worker started no item.");

            await SecondWorker.FinishAsync(
                ScimPushOrderingValues.PushLab.Feed,
                ScimPushOrderingValues.PushLab.Regrouped,
                unrelated,
                ScimPushResult.Confirmed,
                null,
                _cancellationToken);
        }

        internal async Task ArrangeProvedAsync()
        {
            await ArrangeIndependentConfirmedAsync();
            await ApplyProofAsync();
        }

        internal Task<bool> ApplyProofAsync() => FirstWorker.ApplyOrderProofAsync(
            ScimPushOrderingValues.PushLab.Feed,
            ScimPushOrderingValues.PushLab.Dependent.Id,
            (_, _, _) => Task.FromResult<ScimPushOrderEvidence?>(
                new ScimPushOrderEvidence
                {
                    EvidenceId = new Guid("6d1f3c2a-8b4e-4f7a-9c1d-2e3f4a5b6c7d"),
                    Satisfied = new ScimPushPrerequisites { Resources = ["1"] },
                }),
            _cancellationToken);

        internal async Task ArrangeDependentConfirmedAsync()
        {
            await ArrangeProvedAsync();
            var last = await SecondWorker.BeginAsync(
                    ScimPushOrderingValues.PushLab.Feed,
                    ScimPushOrderingValues.PushLab.Regrouped,
                    _cancellationToken)
                ?? throw new InvalidOperationException("The proved item did not start.");

            await SecondWorker.FinishAsync(
                ScimPushOrderingValues.PushLab.Feed,
                ScimPushOrderingValues.PushLab.Regrouped,
                last,
                ScimPushResult.Confirmed,
                null,
                _cancellationToken);
        }

        /// <summary>Purges the confirmed items and cleans their processing history.</summary>
        internal async Task ArrangePurgedAsync()
        {
            await ArrangeDependentConfirmedAsync();
            await Store.PurgeAsync(TimeSpan.Zero, 10, _cancellationToken);
            await History.CleanAsync(TimeSpan.Zero, TimeSpan.FromTicks(1), 10, _cancellationToken);
        }

        /// <summary>Stages an item under the later disclosure revision.</summary>
        internal async Task ArrangeLaterStagedAsync()
        {
            await ArrangePurgedAsync();
            await Store.StageAsync(
                ScimPushOrderingValues.PushLab.Current,
                false,
                ScimPushOrderingValues.PushLab.Received,
                Digest,
                _cancellationToken);
        }

        internal Task<ScimSetPollPage> PollOriginalAsync() => Store.PollAsync(
            ScimPushOrderingValues.PushLab.Current,
            ScimSetPoll.Read("{\"returnImmediately\":true}"u8.ToArray()),
            1,
            1024,
            item => item.ProtectedToken is [42]
                ? "original"
                : null,
            _cancellationToken);

        internal async Task ArrangeLaterPolledAsync()
        {
            await ArrangeLaterStagedAsync();
            await PollOriginalAsync();
        }

        /// <summary>Stages the polled item as received and a case-distinct item.</summary>
        internal async Task ArrangePairStagedAsync()
        {
            await ArrangeLaterPolledAsync();
            await Store.StageAsync(
                ScimPushOrderingValues.PushLab.Current,
                true,
                ScimPushOrderingValues.PushLab.Received,
                Digest,
                _cancellationToken);

            await Store.StageAsync(
                ScimPushOrderingValues.PushLab.Current,
                false,
                new ScimSetItem("LATER", [41], SubjectUri: "/Devices/41"),
                Digest,
                _cancellationToken);
        }

        internal Task<ScimSetPollPage> PollPairAsync() => Store.PollAsync(
            ScimPushOrderingValues.PushLab.Current,
            ScimSetPoll.Read("{}"u8.ToArray()),
            2,
            1024,
            _ => "original",
            _cancellationToken);

        internal async Task ArrangePairPolledAsync()
        {
            await ArrangePairStagedAsync();
            await PollPairAsync();
        }

        /// <summary>Confirms the acknowledgment through a store whose reads the observer records.</summary>
        internal async Task ConfirmObservedAsync(
            ScimQueryObserver observer
        )
        {
            var services = new ServiceCollection();
            services.AddDbContext<ScimAdapterContext>(options =>
            {
                _host.ConfigureFixture(options);
                options.AddInterceptors(observer);
            });

            services.AddScimResourceStore<ScimAdapterContext>();
            await using var observedProvider = services.BuildServiceProvider();
            await using var observation = observedProvider.CreateAsyncScope();
            await observation
                .ServiceProvider
                .GetRequiredService<IScimSetStore>()
                .ConfirmAsync(
                    ScimPushOrderingValues.PushLab.Current,
                    ScimPushOrderingValues.PushLab.Acknowledgment,
                    _cancellationToken);
        }

        internal async Task ArrangeConfirmedAsync()
        {
            await ArrangePairPolledAsync();
            await ConfirmObservedAsync(new ScimQueryObserver());
        }

        internal async Task ArrangeReceivedPurgedAsync()
        {
            await ArrangeConfirmedAsync();
            await Store.PurgeAsync(TimeSpan.Zero, 10, _cancellationToken);
        }

        internal Task<bool> ProcessReceivedAsync() => History.ProcessAsync(
            ScimPushOrderingValues.PushLab.Current,
            ScimPushOrderingValues.PushLab.Received.Id,
            (_, _) => Task.FromResult(new ScimSetProcessingProof("local")),
            _cancellationToken);

        internal async Task ArrangeProcessedAsync()
        {
            await ArrangeReceivedPurgedAsync();
            await ProcessReceivedAsync();
            await History.CleanAsync(TimeSpan.Zero, TimeSpan.FromDays(90), 10, _cancellationToken);
        }

        internal Task<bool> ReleaseOriginalAsync() => History.ReleaseOriginalAsync(
            ScimPushOrderingValues.PushLab.Current,
            ScimPushOrderingValues.PushLab.Received.Id,
            "local",
            "applied",
            _cancellationToken);

        internal async Task ArrangeReleasedAsync()
        {
            await ArrangeProcessedAsync();
            await ReleaseOriginalAsync();
            await History.CleanAsync(TimeSpan.FromDays(1), TimeSpan.FromDays(90), 10, _cancellationToken);
        }

        internal async Task ArrangeReleasedCleanedAsync()
        {
            await ArrangeReleasedAsync();
            await History.CleanAsync(TimeSpan.Zero, TimeSpan.FromDays(90), 10, _cancellationToken);
        }
    }
}
