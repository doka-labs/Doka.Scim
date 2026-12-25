using Doka.Scim.Protocol.Events;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimPushOrderingSpecification<TServer>
{
    /// <summary>The event stores of one host over a clock the test moves.</summary>
    private sealed class InspectionLab : IAsyncDisposable
    {
        private readonly CancellationToken _cancellationToken;
        private readonly ScimAdapterHost _host;
        private readonly AsyncServiceScope _scope;

        private InspectionLab(
            ScimAdapterHost host,
            CancellationToken cancellationToken
        )
        {
            _host = host;
            _cancellationToken = cancellationToken;
            _scope = host.CreateScope();
            Context = _scope.ServiceProvider.GetRequiredService<ScimAdapterContext>();
            var owner = _scope.ServiceProvider.GetRequiredService<EfScimStore<ScimAdapterContext>>();
            Sets = new EfScimSetStore<ScimAdapterContext>(Context, owner, Clock);
            Pushes = new EfScimPushStore<ScimAdapterContext>(Context, owner, Clock);
            History = new EfScimSetProcessing<ScimAdapterContext>(Context, owner, Clock);
            Inspection = new EfScimSetInspection<ScimAdapterContext>(Context, Clock);
        }

        internal ScimSteppedClock Clock { get; } = new();

        private ScimAdapterContext Context { get; }

        internal EfScimSetStore<ScimAdapterContext> Sets { get; }

        internal EfScimPushStore<ScimAdapterContext> Pushes { get; }

        internal EfScimSetProcessing<ScimAdapterContext> History { get; }

        internal EfScimSetInspection<ScimAdapterContext> Inspection { get; }

        public async ValueTask DisposeAsync()
        {
            await _scope.DisposeAsync();
            await _host.DisposeAsync();
        }

        internal static async Task<InspectionLab> StartAsync(
            ScimTestDatabase database,
            CancellationToken cancellationToken
        ) => new(await ScimAdapterHost.StartAsync(database, cancellationToken), cancellationToken);

        /// <summary>Adds publications of the given subjects in order; one without content is blocked.</summary>
        internal Task PublishAsync(
            ScimSetFeed feed,
            params (string Id, string Subject, byte[]? Content)[] items
        )
        {
            var now = Clock.GetUtcNow()
                .UtcTicks;

            return AddPublicationsAsync(
                Context,
                feed,
                items
                    .Select((item, index) => (item.Id, item.Subject, (long)index + 1, now + index, item.Content))
                    .ToArray(),
                _cancellationToken);
        }

        /// <summary>Starts the next push attempt, which must find a due event.</summary>
        internal async Task<ScimPushAttempt> BeginAsync(
            ScimSetFeed feed,
            ScimPushPolicy policy
        ) => await Pushes.BeginAsync(feed, policy, _cancellationToken)
            ?? throw new InvalidOperationException("No event was due.");

        /// <summary>Sends the next due event with the given result.</summary>
        internal async Task PushAsync(
            ScimSetFeed feed,
            ScimPushPolicy policy,
            ScimPushResult result
        )
        {
            var attempt = await BeginAsync(feed, policy);
            await Pushes.FinishAsync(feed, policy, attempt, result, null, _cancellationToken);
        }

        /// <summary>Stores one received event and its processing, released when evidence is given.</summary>
        internal async Task ProcessReceivedAsync(
            ScimSetFeed feed,
            string id,
            string? release
        )
        {
            await Sets.StageAsync(feed, true, new ScimSetItem(id, [1]), PushLab.Digest, _cancellationToken);
            await History.ProcessAsync(
                feed,
                id,
                (_, _) => Task.FromResult(new ScimSetProcessingProof("applied") { OriginalReleaseEvidence = release }),
                _cancellationToken);
        }
    }
}
