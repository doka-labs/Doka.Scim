using System.Collections.Immutable;
using Doka.AspNetCore.Scim;
using Doka.AspNetCore.Scim.Events;
using Doka.EntityFrameworkCore.Scim.Specification.Infrastructure;
using Doka.Scim.Protocol.Async;
using Doka.Scim.Protocol.Events;
using Doka.Scim.Protocol.Patch;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.IdentityModel.Tokens;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimCoupledLifecycleSpecification<TServer>
{
    /// <summary>
    /// A user whose activation patch is coupled to a lifecycle SET: first rejected before the commit, then committed
    /// without a confirmation, then replayed. Each stage adds one attempt.
    /// </summary>
    private sealed class LifecycleLab : IAsyncDisposable
    {
        internal const string EventPrefix = "urn:ietf:params:scim:event:prov:";

        private readonly CancellationToken _cancellationToken;

        private readonly ScimAdapterHost _host;

        private readonly ImmutableArray<ScimPatchOperation> _patch = ScimPatchParser.Parse(
            ("""{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":"""u8
                + """[{"op":"add","path":"ACTIVE","value":true}]}"""u8).ToArray(),
            ScimCoupledLifecycleValues.LifecycleLab.User);

        private readonly ServiceProvider _provider;
        private readonly ECDsa _signer;

        private ScimResourceSnapshot? _created;

        private LifecycleLab(
            ScimAdapterHost host,
            CancellationToken cancellationToken
        )
        {
            _host = host;
            _cancellationToken = cancellationToken;
            _signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            Key = new ECDsaSecurityKey(_signer);
            var authority = new Subscription(
                new ScimSetFeedGrant(
                    ScimCoupledLifecycleValues.LifecycleLab.Feed,
                    Key,
                    PublisherCredentials: new SigningCredentials(Key, SecurityAlgorithms.EcdsaSha256)));

            var services = new ServiceCollection();
            services.AddScimTestBudget();
            services.AddDbContext<ScimAdapterContext>(builder =>
            {
                host.ConfigureFixture(builder);
                builder.AddInterceptors(Fault);
            });

            services.AddScimResourceStore<ScimAdapterContext>();
            services.AddSingleton<IDataProtectionProvider>(new ScimRetainedKeyRing());
            services.AddSingleton<IScimPublicationSubscriptions>(authority);
            services.AddSingleton<IScimSetFeedAuthority>(authority);
            services.AddScimProvider();
            _provider = services.BuildServiceProvider();
        }

        private ECDsaSecurityKey Key { get; }

        internal CommitFault Fault { get; } = new();

        internal ScimResourceSnapshot Created => _created
            ?? throw new InvalidOperationException("The user of the lab was not created.");

        internal string Id => Created
                .Resource
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The user of the lab has no id.");

        public async ValueTask DisposeAsync()
        {
            await _provider.DisposeAsync();
            _signer.Dispose();
            await _host.DisposeAsync();
        }

        /// <summary>Starts the lab with the created, inactive user.</summary>
        internal static async Task<LifecycleLab> StartAsync(
            ScimTestDatabase database,
            CancellationToken cancellationToken
        )
        {
            var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
            var lab = new LifecycleLab(host, cancellationToken);
            await using var creation = lab.CreateScope();
            lab._created = await creation
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .CreateAsync(
                    ScimCoupledLifecycleValues.LifecycleLab.Scope,
                    ScimCoupledLifecycleValues.LifecycleLab.User,
                    ScimResourceInputValidator.Parse(
                        """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"member"}"""u8
                            .ToArray(),
                        ScimCoupledLifecycleValues.LifecycleLab.User),
                    cancellationToken);

            return lab;
        }

        private AsyncServiceScope CreateScope() => _provider.CreateAsyncScope();

        internal async Task ApplyAsync()
        {
            await using var writer = CreateScope();
            await writer
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .PatchAsync(
                    ScimCoupledLifecycleValues.LifecycleLab.Scope,
                    ScimCoupledLifecycleValues.LifecycleLab.User,
                    Id,
                    _patch,
                    null,
                    _cancellationToken);
        }

        /// <summary>Applies the patch while the commit is rejected before it reaches the database.</summary>
        internal Task<Exception?> RejectBeforeCommitAsync() => WithFaultAsync(fault => fault.BeforeCommit = true);

        /// <summary>Applies the patch while the confirmation of the committed transaction is lost.</summary>
        internal Task<Exception?> LoseConfirmationAsync() => WithFaultAsync(fault => fault.AfterCommit = true);

        internal async Task ArrangeRejectedAsync() => Require<CommitRejected>(await RejectBeforeCommitAsync());

        internal async Task ArrangeCommittedAsync()
        {
            await ArrangeRejectedAsync();
            Require<ConfirmationLost>(await LoseConfirmationAsync());
        }

        internal async Task<ScimResourceSnapshot?> ReadAsync()
        {
            await using var check = CreateScope();

            return await check
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .GetAsync(
                    ScimCoupledLifecycleValues.LifecycleLab.Scope,
                    ScimCoupledLifecycleValues.LifecycleLab.User,
                    Id,
                    _cancellationToken);
        }

        internal async Task<IReadOnlyList<ScimSetItem>> DeliverAsync()
        {
            await using var check = CreateScope();

            return (await check
                .ServiceProvider
                .GetRequiredService<IScimSetStore>()
                .DeliverAsync(
                    ScimCoupledLifecycleValues.LifecycleLab.Feed,
                    10,
                    IScimSetStore.DefaultMaximumBytes,
                    _cancellationToken)).Items;
        }

        /// <summary>Delivers and acknowledges every SET, recovers each through the feed service and verifies its
        /// signature.</summary>
        internal async Task<IReadOnlyList<(string ItemId, JsonElement Claims)>> RecoverAllAsync()
        {
            await using var reader = CreateScope();
            var delivery = reader.ServiceProvider.GetRequiredService<ScimSetFeedService>();
            var caller = new ClaimsPrincipal(new ClaimsIdentity("fixture"));
            List<(string, JsonElement)> recovered = [];
            foreach (var item in await ScimSetFeedDrain.DeliverAllAsync(
                reader.ServiceProvider.GetRequiredService<IScimSetStore>(),
                ScimCoupledLifecycleValues.LifecycleLab.Feed,
                _cancellationToken))
            {
                var original =
                    await delivery.RecoverAsync(
                        caller,
                        ScimCoupledLifecycleValues.LifecycleLab.Feed.FeedId,
                        false,
                        item.Id,
                        _cancellationToken)
                    ?? throw new InvalidOperationException("A delivered SET has no original.");

                recovered.Add(
                    (item.Id,
                        ScimSetCodec.Verify(
                            original,
                            ScimCoupledLifecycleValues.LifecycleLab.Feed.Issuer,
                            ScimCoupledLifecycleValues.LifecycleLab.Feed.Audience,
                            Key)));
            }

            return recovered;
        }

        private static void Require<TException>(
            Exception? failure
        )
            where TException : Exception
        {
            if (failure is not TException)
            {
                throw new InvalidOperationException(
                    $"The attempt did not fail with {typeof(TException).Name}.",
                    failure);
            }
        }

        private async Task<Exception?> WithFaultAsync(
            Action<CommitFault> arm
        )
        {
            arm(Fault);
            try
            {
                return await Record.ExceptionAsync(ApplyAsync);
            }
            finally
            {
                Fault.BeforeCommit = false;
                Fault.AfterCommit = false;
            }
        }
    }

    private sealed class CommitRejected : Exception;

    private sealed class ConfirmationLost : Exception;

    /// <summary>
    /// Fails the commit of a journal write before or after it reaches the database and records the SET deliveries
    /// the rejected transaction staged.
    /// </summary>
    private sealed class CommitFault : DbTransactionInterceptor
    {
        internal bool BeforeCommit { get; set; }

        internal bool AfterCommit { get; set; }

        internal int? RejectedDeliveries { get; private set; }

        public override ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        )
        {
            var tracker = eventData.Context?.ChangeTracker;
            if (BeforeCommit
                && tracker is not null
                && tracker
                    .Entries<ScimJournalEntry>()
                    .Any(row => row.State == EntityState.Added))
            {
                RejectedDeliveries = tracker
                    .Entries<ScimSetDelivery>()
                    .Count(row => row.State == EntityState.Added);

                throw new CommitRejected();
            }

            return ValueTask.FromResult(result);
        }

        public override Task TransactionCommittedAsync(
            DbTransaction transaction,
            TransactionEndEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            var tracker = eventData.Context?.ChangeTracker;
            if (AfterCommit
                && tracker is not null
                && tracker
                    .Entries<ScimJournalEntry>()
                    .Any(row => row.State == EntityState.Added))
            {
                throw new ConfirmationLost();
            }

            return Task.CompletedTask;
        }
    }

    private sealed class Subscription : IScimSetFeedAuthority, IScimPublicationSubscriptions
    {
        private readonly ScimSetFeedGrant _grant;

        public Subscription(
            ScimSetFeedGrant grant
        )
        {
            _grant = grant;
        }

        public Task<IReadOnlyList<ScimPublicationTarget>> ResolveSubscriptionsAsync(
            ScimPublicationChange change,
            CancellationToken cancellationToken
        ) => Task.FromResult<IReadOnlyList<ScimPublicationTarget>>(
        [
            new ScimPublicationTarget(
                _grant,
                "active-agreement",
                _ => true,
                (_, _) => true,
                _ => true,
                CoupleActive: true),
        ]);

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
