using System.Text.Json.Nodes;
using Doka.EntityFrameworkCore.Scim.Specification.Infrastructure;
using Doka.Scim.Protocol.Async;
using Doka.Scim.Protocol.Events;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.IdentityModel.Tokens;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     RFC 8936 polls through the transport-free entry, driven with a hand-built operation context and a real store,
///     the way a file channel calls them.
/// </summary>
public abstract partial class ScimSetDeliveryOperationSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const string FeedId = "account";

    protected ScimSetDeliveryOperationSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PollThenAcknowledge_TheNextPollNoLongerReturnsTheSet(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var channel = new Channel(host);
        var id = await channel.PublishAsync(cancellationToken);
        var first = await channel.PollAsync(FeedId, """{"returnImmediately":true}""", cancellationToken);
        Assert.True(
            Sets(first)
                .ContainsKey(id));

        // Act
        await channel.PollAsync(FeedId, $$"""{"ack":["{{id}}"],"returnImmediately":true}""", cancellationToken);
        var next = await channel.PollAsync(FeedId, """{"returnImmediately":true}""", cancellationToken);

        // Assert
        Assert.Equal(ScimSetDeliveryAnswer.Polled, next.Answer);
        Assert.False(
            Sets(next)
                .ContainsKey(id));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PollOfAFeedWithoutAGrant_RejectsWith404(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var channel = new Channel(host);

        // Act
        var failure = await Record.ExceptionAsync(() => channel.PollAsync(
            "unknown",
            """{"returnImmediately":true}""",
            cancellationToken));

        // Assert
        var rejected = Assert.IsType<ScimProtocolException>(failure);
        Assert.Equal(ScimHttpStatusCodes.NotFound, rejected.Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_LongPollWithAnAcknowledgment_PassesTheAcknowledgmentToTheStoreOnlyOnce(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var channel = new Channel(host);
        var id = await channel.PublishAsync(cancellationToken);
        await channel.PollAsync(FeedId, """{"returnImmediately":true}""", cancellationToken);
        List<ScimSetPoll> recorded = [];

        // Act
        await channel.PollAsync(
            FeedId,
            $$"""{"ack":["{{id}}"],"returnImmediately":false}""",
            recorded,
            cancellationToken);

        // Assert
        Assert.Equal(2, recorded.Count);
        Assert.Equal([id], recorded[0].Acknowledged);
        Assert.Empty(recorded[1].Acknowledged);
    }

    private static JsonObject Sets(
        ScimSetDeliveryOutcome outcome
    ) => Assert.IsType<JsonObject>(outcome.Result?["sets"]);

    /// <summary>A channel without HTTP that publishes and polls one feed over the store of the host.</summary>
    private sealed class Channel : IAsyncDisposable
    {
        private readonly ClaimsPrincipal _caller = new(
            new ClaimsIdentity([new Claim(ClaimTypes.Name, "client")], "channel"));

        private readonly ServiceProvider _provider;
        private readonly ECDsa _signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        internal Channel(
            ScimAdapterHost host
        )
        {
            var key = new ECDsaSecurityKey(_signer);
            var grant = new ScimSetFeedGrant(
                new ScimSetFeed(
                    new ScimProvisioningScope("tenant", "source", "actor"),
                    FeedId,
                    "version1",
                    "issuer",
                    "audience",
                    "receiver"),
                key,
                PublisherCredentials: new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256));

            var services = new ServiceCollection();
            services.AddScimTestBudget();
            services.AddDbContext<ScimAdapterContext>(host.ConfigureFixture);
            services.AddScimResourceStore<ScimAdapterContext>();
            services.AddSingleton<IDataProtectionProvider>(new ScimRetainedKeyRing());
            services.AddSingleton<IScimSetFeedAuthority>(new Authority(grant));
            services.AddSingleton(new ScimSetTransportOptions());
            services.AddSingleton(TimeProvider.System);
            services.AddScoped<ScimSetFeedService>();
            _provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        }

        public async ValueTask DisposeAsync()
        {
            await _provider.DisposeAsync();
            _signer.Dispose();
        }

        internal async Task<string> PublishAsync(
            CancellationToken cancellationToken
        )
        {
            await using var scope = _provider.CreateAsyncScope();

            return await scope
                .ServiceProvider
                .GetRequiredService<ScimSetFeedService>()
                .PublishAsync(
                    _caller,
                    FeedId,
                    "transaction-1",
                    "/Users/1",
                    ScimSecurityEvents.Transition(ScimEventUris.FeedAdd),
                    TimeProvider.System.GetUtcNow(),
                    cancellationToken);
        }

        internal Task<ScimSetDeliveryOutcome> PollAsync(
            string feedId,
            string body,
            CancellationToken cancellationToken
        ) => PollAsync(feedId, body, (Rounds?)null, cancellationToken);

        /// <summary>
        ///     Polls the feed; with a list, the poll waits one round for new events and the list receives every
        ///     request that reaches the store.
        /// </summary>
        internal Task<ScimSetDeliveryOutcome> PollAsync(
            string feedId,
            string body,
            List<ScimSetPoll> recorded,
            CancellationToken cancellationToken
        ) => PollAsync(feedId, body, new Rounds(recorded, 1), cancellationToken);

        /// <summary>
        ///     Polls the feed; with rounds, the poll may wait the given number of rounds before its timeout ends,
        ///     and the rounds receive every request that reaches the store.
        /// </summary>
        internal async Task<ScimSetDeliveryOutcome> PollAsync(
            string feedId,
            string body,
            Rounds? rounds,
            CancellationToken cancellationToken
        )
        {
            await using var scope = _provider.CreateAsyncScope();
            var services = rounds is null
                ? scope.ServiceProvider
                : new WaitingServices(scope.ServiceProvider, rounds, this);

            var context = new ScimOperationContext(_caller, services, ScimHttpMethods.Post);
            var request = new ScimSetDeliveryRequest
            {
                Push = false,
                FeedId = feedId,
                Method = ScimHttpMethods.Post,
                ContentType = "application/json",
                ContentLanguage = [],
                ReadBodyAsync = _ => Task.FromResult<ReadOnlyMemory<byte>>(Encoding.UTF8.GetBytes(body)),
            };

            return await ScimSetDeliveryOperation.ExecuteAsync(context, request, cancellationToken);
        }
    }

    /// <summary>
    ///     The waiting rounds a poll may take before its timeout ends, the list of the requests that reach the store
    ///     and an optional step on the polling channel that runs once the first round is answered.
    /// </summary>
    private sealed record Rounds(
        List<ScimSetPoll> Recorded,
        int Waiting,
        Func<Channel, Task>? AfterFirstRound = null
    );

    /// <summary>
    ///     The services of one waiting poll: a store that records each poll request, a clock that lets the given
    ///     rounds wait, and a poll timeout that allows those waits.
    /// </summary>
    private sealed class WaitingServices : IServiceProvider
    {
        private readonly RoundClock _clock;
        private readonly ScimSetTransportOptions _options = new() { PollTimeout = TimeSpan.FromMilliseconds(1) };
        private readonly IServiceProvider _scope;
        private readonly IScimSetStore _store;

        internal WaitingServices(
            IServiceProvider scope,
            Rounds rounds,
            Channel channel
        )
        {
            _scope = scope;
            _clock = new RoundClock(rounds.Waiting);
            _store = new ScimRecordingSetStore(
                scope.GetRequiredService<IScimSetStore>(),
                rounds.Recorded,
                rounds.AfterFirstRound is { } step
                    ? () => step(channel)
                    : null);
        }

        public object? GetService(
            Type serviceType
        ) => serviceType == typeof(IScimSetStore)
            ? _store
            : serviceType == typeof(TimeProvider)
                ? _clock
                : serviceType == typeof(ScimSetTransportOptions)
                    ? _options
                    : _scope.GetService(serviceType);
    }

    /// <summary>
    ///     Reports no elapsed time to the start and the given number of waiting rounds, and the end of any timeout
    ///     after them.
    /// </summary>
    private sealed class RoundClock : TimeProvider
    {
        private readonly int _quietReads;
        private int _reads;

        internal RoundClock(
            int waitingRounds
        )
        {
            _quietReads = waitingRounds + 1;
        }

        public override long GetTimestamp() => Interlocked.Increment(ref _reads) <= _quietReads
            ? 0
            : long.MaxValue / 2;
    }

    private sealed class Authority : IScimSetFeedAuthority
    {
        private readonly ScimSetFeedGrant _grant;

        internal Authority(
            ScimSetFeedGrant grant
        )
        {
            _grant = grant;
        }

        public Task<ScimSetFeedGrant?> ResolveAsync(
            ClaimsPrincipal caller,
            string feedId,
            ScimSetFeedOperation operation,
            CancellationToken cancellationToken
        ) => Task.FromResult(
            feedId == _grant.Feed.FeedId
                ? _grant
                : null);
    }
}
