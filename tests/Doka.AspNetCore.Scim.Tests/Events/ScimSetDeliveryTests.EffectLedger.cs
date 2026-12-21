using System.Collections.Immutable;
using System.IO;
using Doka.Scim.Protocol.Async;
using Microsoft.Data.Sqlite;

namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    private sealed class EffectLedger : IAsyncDisposable
    {
        private readonly string _connectionString;
        private readonly SetHost _host;
        private readonly string _path = Path.GetTempFileName();
        private readonly SqliteConnection _target;
        private ScimSetFeed? _publishedFeed;

        private EffectLedger(
            SetHost host
        )
        {
            _host = host;
            _connectionString = $"Data Source={_path};Pooling=False";
            _target = new SqliteConnection(_connectionString);
            EffectTime = host
                .Clock
                .GetUtcNow()
                .AddMinutes(-3);
        }

        internal DateTimeOffset EffectTime { get; set; }

        internal string First { get; private set; } = string.Empty;
        internal string Second { get; private set; } = string.Empty;

        public async ValueTask DisposeAsync()
        {
            await _target.DisposeAsync();
            File.Delete(_path);
        }

        internal static async Task<EffectLedger> StartAsync(
            SetHost host,
            CancellationToken cancellationToken
        )
        {
            var ledger = new EffectLedger(host);
            try
            {
                await ledger._target.OpenAsync(cancellationToken);
                await using var command = ledger._target.CreateCommand();
                command.CommandText = """
                PRAGMA journal_mode=WAL;
                CREATE TABLE Account (Id INTEGER PRIMARY KEY, Active INTEGER NOT NULL);
                INSERT INTO Account VALUES(1,0);
                CREATE TABLE Effects (Signal TEXT PRIMARY KEY, Sequence INTEGER NOT NULL, Active INTEGER NOT NULL);
                """;

                await command.ExecuteNonQueryAsync(cancellationToken);
                host.Authority.EffectSource = ledger.ReadEffectAsync;

                return ledger;
            }
            catch
            {
                await ledger.DisposeAsync();
                throw;
            }
        }

        internal Task<string> SignalAsync(
            string signal,
            CancellationToken cancellationToken
        ) => SignalAsync(signal, "normal", cancellationToken);

        internal async Task<string> SignalAsync(
            string signal,
            string tenant,
            CancellationToken cancellationToken
        )
        {
            await using var scope = _host.Services.CreateAsyncScope();

            return await scope
                .ServiceProvider
                .GetRequiredService<ScimSetFeedService>()
                .PublishConfirmedLifecycleAsync(Authority.Principal(tenant), "account", signal, cancellationToken);
        }

        internal async Task<SqliteTransaction> StageAsync(
            bool active,
            string signal,
            long sequence,
            CancellationToken cancellationToken
        )
        {
            var transaction = _target.BeginTransaction();
            try
            {
                await using var write = _target.CreateCommand();
                write.Transaction = transaction;
                write.CommandText = "UPDATE Account SET Active=$active WHERE Id=1; "
                    + "INSERT INTO Effects VALUES($signal,$sequence,$active)";

                write.Parameters.AddWithValue("$active", active);
                write.Parameters.AddWithValue("$signal", signal);
                write.Parameters.AddWithValue("$sequence", sequence);
                await write.ExecuteNonQueryAsync(cancellationToken);

                return transaction;
            }
            catch
            {
                await transaction.DisposeAsync();
                throw;
            }
        }

        internal Task<string> PublishUnconfirmedAsync(
            bool preSigned,
            CancellationToken cancellationToken
        ) => preSigned
            ? PublishUnconfirmedSignedAsync(cancellationToken)
            : PublishUnconfirmedAsync(cancellationToken);

        private Task<string> PublishUnconfirmedAsync(
            CancellationToken cancellationToken
        ) => _host.Feeds.PublishAsync(
            _host.Actor,
            "account",
            "unconfirmed",
            "/Users/1",
            ScimSecurityEvents.Transition(ScimEventUris.Activate),
            EffectTime,
            cancellationToken);

        private async Task<string> PublishUnconfirmedSignedAsync(
            CancellationToken cancellationToken
        )
        {
            var grant = await _host.GrantAsync("account", ScimSetFeedOperation.Publish, cancellationToken);
            var unconfirmedSigned = ScimSetCodec.Sign(
                grant.Feed.Issuer,
                grant.Feed.Audience,
                "unconfirmed",
                "/Users/1",
                ScimSecurityEvents.Transition(ScimEventUris.Activate),
                EffectTime,
                Assert.IsType<SigningCredentials>(grant.PublisherCredentials, exactMatch: false));

            return await _host.Feeds.PublishAsync(_host.Actor, "account", unconfirmedSigned, cancellationToken);
        }

        /// <summary>Runs the first <paramref name="steps" /> stages of the ledger in their fixed order.</summary>
        internal async Task ArrangeAsync(
            int steps,
            CancellationToken cancellationToken
        )
        {
            Func<CancellationToken, Task>[] stages =
            [
                token => WriteAsync(true, "rolled-back", 1, false, token),
                token => ArrangeFailureAsync<ScimProtocolException>(() => SignalAsync("rolled-back", token)),
                token => WriteAsync(true, "one", 1, true, token),
                token => WriteAsync(false, "two", 2, true, token),
                SignalWithoutSigningAsync,
                token => ArrangeRefusalAsync(() => SignalAsync("two", token), 409),
                token => ArrangeRefusalAsync(() => SignalAsync("one", "other-tenant", token), 404),
                SignalConcurrentlyAsync,
                async token => Second = await SignalAsync("two", token),
                async token => Arranged(
                    await SignalAsync("one", token) == First,
                    "the repeated signal returned its event"),
                token => ArrangeRefusalAsync(() => PublishUnconfirmedAsync(token), 409),
                token => ArrangeRefusalAsync(() => PublishUnconfirmedSignedAsync(token), 409),
                DeliverConfirmAndPurgeAsync,
                SignalAfterThePurgeAsync,
            ];

            foreach (var stage in stages.Take(steps))
            {
                await stage(cancellationToken);
            }
        }

        private async Task SignalWithoutSigningAsync(
            CancellationToken cancellationToken
        )
        {
            _host.Authority.CanSign = false;
            await ArrangeFailureAsync<InvalidOperationException>(() => SignalAsync("one", cancellationToken));
            _host.Authority.CanSign = true;
        }

        private async Task SignalConcurrentlyAsync(
            CancellationToken cancellationToken
        )
        {
            var concurrent = await Task.WhenAll(
                SignalAsync("one", cancellationToken),
                SignalAsync("one", cancellationToken));

            Arranged(concurrent[0] == concurrent[1], "both concurrent signals returned one event");
            First = concurrent[0];
        }

        private async Task DeliverConfirmAndPurgeAsync(
            CancellationToken cancellationToken
        )
        {
            var feed = (await _host.GrantAsync("account", ScimSetFeedOperation.Publish, cancellationToken)).Feed;
            _publishedFeed = feed;
            await _host.Sets.DeliverAsync(feed, 10, IScimSetStore.DefaultMaximumBytes, cancellationToken);
            await _host.Sets.ConfirmAsync(
                feed,
                new ScimSetPoll(0, true, [First, Second], ImmutableDictionary<string, string>.Empty),
                cancellationToken);

            await _host.Sets.PurgeAsync(TimeSpan.Zero, 10, cancellationToken);
        }

        private async Task SignalAfterThePurgeAsync(
            CancellationToken cancellationToken
        )
        {
            var feed = _publishedFeed
                ?? throw new InvalidOperationException("The feed was not delivered and purged yet.");

            _host.Authority.CanSign = false;
            Arranged(await SignalAsync("one", cancellationToken) == First, "the purged signal returned its event");
            await _host.Sets.DeliverAsync(feed, 10, IScimSetStore.DefaultMaximumBytes, cancellationToken);
        }

        private async Task WriteAsync(
            bool active,
            string signal,
            long sequence,
            bool commit,
            CancellationToken cancellationToken
        )
        {
            await using var transaction = await StageAsync(active, signal, sequence, cancellationToken);
            await ArrangeFailureAsync<ScimProtocolException>(() => SignalAsync(signal, cancellationToken));
            if (commit)
            {
                await transaction.CommitAsync(cancellationToken);
            }
        }

        private async Task<ScimApplicationEffect?> ReadEffectAsync(
            string signal,
            CancellationToken cancellationToken
        )
        {
            await using var history = new SqliteConnection(_connectionString);
            await history.OpenAsync(cancellationToken);
            await using var read = history.CreateCommand();
            read.CommandText = "SELECT Sequence,Active FROM Effects WHERE Signal=$id";
            read.Parameters.AddWithValue("$id", signal);
            await using var reader = await read.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                return null;
            }

            return new ScimApplicationEffect(
                "normal",
                "source",
                "directory",
                "link",
                signal,
                "/Users/1",
                "txn-" + signal,
                "effect-" + signal,
                reader.GetInt64(0),
                2,
                1,
                1,
                reader.GetBoolean(1),
                EffectTime);
        }
    }
}
