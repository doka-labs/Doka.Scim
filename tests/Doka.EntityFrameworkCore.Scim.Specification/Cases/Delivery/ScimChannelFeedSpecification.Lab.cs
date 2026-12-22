using Doka.AspNetCore.Scim;
using Doka.AspNetCore.Scim.Events;
using Doka.Scim.Protocol.Admission;
using Doka.Scim.Protocol.Async;
using Doka.Scim.Protocol.Events;
using Doka.Scim.Protocol.Importing;
using Doka.Scim.Protocol.Patch;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.IdentityModel.Tokens;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimChannelFeedSpecification<TServer>
{
    /// <summary>
    ///     Channel <c>all</c> reads and writes every field of a user, channel <c>narrow</c> reads every field but the
    ///     title and the activation. Feed <c>feed-all</c> serves channel all, feed <c>feed-narrow</c> serves channel
    ///     narrow, and every change is offered to both feeds in Full mode with a notice fallback.
    /// </summary>
    private sealed class FeedLab : IAsyncDisposable
    {
        internal const string AllFeed = "feed-all";
        internal const string NarrowFeed = "feed-narrow";
        internal const string UnboundFeed = "feed-unbound";

        /// <summary>The feed of channel <c>work</c>, which reads only the work emails of a user.</summary>
        internal const string WorkFeed = "feed-work";

        /// <summary>The file channel of the main source, which creates and replaces users.</summary>
        private const string FileChannel = "file";

        /// <summary>The file channel of an extra source, which patches the users its keys select.</summary>
        private const string ExtraFileChannel = "extra-file";

        private readonly CancellationToken _cancellationToken;
        private readonly ScimAdapterHost _host;

        private readonly ScimProvisioningScope _inventory = new("channels", "source", "client");
        private readonly ServiceProvider _provider;
        private readonly ECDsa _signer;
        private readonly Subscription _subscription;

        private FeedLab(
            ScimAdapterHost host,
            CancellationToken cancellationToken
        )
        {
            _host = host;
            _cancellationToken = cancellationToken;
            _signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            Key = new ECDsaSecurityKey(_signer);
            _subscription = new Subscription(Key);
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddDbContext<ScimAdapterContext>(host.ConfigureFixture);
            services.AddScimResourceStore<ScimAdapterContext>();
            services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
            services.AddSingleton<IScimPublicationSubscriptions>(_subscription);
            services.AddSingleton<IScimSetFeedAuthority>(_subscription);
            services.AddSingleton<IScimProvisioningAccessResolver>(new FileAccess(_inventory));
            services.AddScimChannels(
                new ScimResourceCatalog([User]),
                channels => channels
                    .Add(Channel("all", ScimTestChannels.Full(User)))
                    .Add(Channel(FileChannel, ScimTestChannels.Full(User), ScimChannelKind.File))
                    .Add(
                        Channel(
                            ExtraFileChannel,
                            ScimTestChannels.Full(User),
                            ScimChannelKind.File,
                            ScimChannelOperations.Read | ScimChannelOperations.Patch))
                    .Add(
                        Channel(
                            "narrow",
                            ScimTestChannels.Except(User, path => path is "title" or "active", _ => true)))
                    .Add(Channel("work", WorkEmails()))
                    .AddFeed(AllFeed, "all")
                    .AddFeed(NarrowFeed, "narrow")
                    .AddFeed(WorkFeed, "work"));

            services.AddScimProvider();
            _provider = services.BuildServiceProvider();
            Fields = _provider
                .GetRequiredService<ScimChannelRegistry>()
                .FieldsOf("channels");
        }

        private static ScimResourceTypeDefinition User => ScimIdentityResourceTypes.User;

        private ECDsaSecurityKey Key { get; }

        private IScimChannelFields Fields { get; }

        /// <summary>Gets the scope of channel all, which writes every field.</summary>
        private ScimProvisioningScope Writer => _inventory.WithChannel("all", Fields);

        /// <summary>Gets the scope of channel narrow, which reads neither the title nor the activation.</summary>
        internal ScimProvisioningScope Narrow => _inventory.WithChannel("narrow", Fields);

        public async ValueTask DisposeAsync()
        {
            await _provider.DisposeAsync();
            _signer.Dispose();
            await _host.DisposeAsync();
        }

        /// <summary>Offers every following change to a feed that no channel serves as well.</summary>
        internal void OfferUnboundFeed() => _subscription.OfferUnbound = true;

        /// <summary>Offers every following change to the feed of channel <c>work</c> as well.</summary>
        internal void OfferWorkFeed() => _subscription.OfferWork = true;

        /// <summary>Couples a change of the activation to a lifecycle SET in every following publication.</summary>
        internal void CoupleActivation() => _subscription.CoupleActive = true;

        /// <summary>
        ///     Requires a Full event of every following change before its commit, without a notice fallback.
        /// </summary>
        internal void RequireFullEvents() => _subscription.StrictFull = true;

        /// <summary>Publishes every following change as a notice of its changed attributes only.</summary>
        internal void RequireNotices() => _subscription.NoticeOnly = true;

        /// <summary>Confirms an activation of the user with every following change.</summary>
        internal void ConfirmActivation() => _subscription.ConfirmActivation = true;

        internal static async Task<FeedLab> StartAsync(
            ScimTestDatabase database,
            CancellationToken cancellationToken
        )
        {
            var host = await ScimAdapterHost.StartAsync(database, cancellationToken);

            return new FeedLab(host, cancellationToken);
        }

        internal async Task<string> CreateAsync(
            string body
        )
        {
            await using var scope = _provider.CreateAsyncScope();
            var created = await scope
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .CreateAsync(
                    Writer,
                    User,
                    ScimResourceInputValidator.Parse(Encoding.UTF8.GetBytes(body), User),
                    _cancellationToken);

            return ScimChannelHarness.Id(created);
        }

        internal async Task PatchAsync(
            string id,
            string patch
        )
        {
            await using var scope = _provider.CreateAsyncScope();
            await scope
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .PatchAsync(
                    Writer,
                    User,
                    id,
                    ScimPatchParser.Parse(Encoding.UTF8.GetBytes(patch), User),
                    null,
                    _cancellationToken);
        }

        internal async Task<ScimResourceSnapshot> GetAsync(
            ScimProvisioningScope reader,
            string id
        )
        {
            await using var scope = _provider.CreateAsyncScope();

            return await scope
                    .ServiceProvider
                    .GetRequiredService<IScimResourceService>()
                    .GetAsync(reader, User, id, _cancellationToken)
                ?? throw new InvalidOperationException("The arranged user is missing.");
        }

        /// <summary>
        ///     Runs the records as a changes file: the main file channel maps number to the key, login to userName and
        ///     title to title; the extra file channel maps number to the key and title to title.
        /// </summary>
        internal async Task<ScimSourceSyncReport> RunFileAsync(
            bool extra,
            params ScimSourceRow[] rows
        )
        {
            await using var scope = _provider.CreateAsyncScope();
            var caller = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "file-job")], "job"));
            var host = new ScimFileRunHost(
                caller,
                scope.ServiceProvider,
                new ScimResourceCatalog([User]),
                new ScimLocalAdmission(new ScimAdmissionOptions(), TimeProvider.System));

            List<ScimImportField> fields = [new(["title"], new ScimFilterPath(null, "title", null))];
            if (!extra)
            {
                fields.Add(new ScimImportField(["login"], new ScimFilterPath(null, "userName", null)));
            }

            var channel = new ScimFileChannel(
                extra
                    ? ExtraFileChannel
                    : FileChannel,
                new ScimFileResource(new ScimImportMap(User, fields), ["number"]),
                ScimSourceRemoval.Deactivate);

            return await channel.RunAsync(
                host,
                new ScimSourceSnapshot(rows, []),
                ScimSourceSyncMode.Changes,
                _cancellationToken);
        }

        /// <summary>Counts the publications staged for the feed, delivered and blocked ones alike.</summary>
        internal async Task<int> PublicationsAsync(
            string feedId
        )
        {
            await using var scope = _provider.CreateAsyncScope();

            return await scope
                .ServiceProvider
                .GetRequiredService<ScimAdapterContext>()
                .Set<ScimSetDelivery>()
                .CountAsync(row => row.Agreement == Subscription.Agreement(feedId), _cancellationToken);
        }

        /// <summary>
        /// Delivers and acknowledges the SETs that the feed holds, in order, and returns their verified claims.
        /// </summary>
        internal async Task<IReadOnlyList<JsonElement>> EventsAsync(
            string feedId
        )
        {
            await using var scope = _provider.CreateAsyncScope();
            var feed = Subscription.Feed(feedId);
            var items = await ScimSetFeedDrain.DeliverAllAsync(
                scope.ServiceProvider.GetRequiredService<IScimSetStore>(),
                feed,
                _cancellationToken);

            var service = scope.ServiceProvider.GetRequiredService<ScimSetFeedService>();
            var caller = new ClaimsPrincipal(new ClaimsIdentity("fixture"));
            List<JsonElement> claims = [];
            foreach (var item in items)
            {
                var original = await service.RecoverAsync(caller, feedId, false, item.Id, _cancellationToken)
                    ?? throw new InvalidOperationException("A delivered SET has no original.");

                claims.Add(await ScimSetCodec.VerifyAsync(original, feed.Issuer, feed.Audience, Key));
            }

            return claims;
        }

        /// <summary>Reads every field of a user but the emails, and of the emails only those of type work.</summary>
        private static ScimChannelResourceGrant WorkEmails()
        {
            var read = ScimTestChannels
                .Except(User, path => path == "emails", _ => true)
                .Read
                .Add("emails[type eq \"work\"]");

            return new ScimChannelResourceGrant(User.Name, read, []);
        }

        private static ScimChannel Channel(
            string id,
            ScimChannelResourceGrant grant,
            ScimChannelKind kind = ScimChannelKind.Scim,
            ScimChannelOperations operations = ScimTestChannels.All
        ) => new(id, kind, operations, [], [grant]) { TenantId = "channels" };
    }

    /// <summary>Grants the file jobs the inventory of the feeds.</summary>
    private sealed class FileAccess : IScimProvisioningAccessResolver
    {
        private readonly ScimProvisioningScope _inventory;

        internal FileAccess(
            ScimProvisioningScope inventory
        )
        {
            _inventory = inventory;
        }

        public ValueTask<ScimProvisioningAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition resourceType,
            ScimProvisioningOperation operation,
            string? resourceId,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimProvisioningAccess?>(
            new ScimProvisioningAccess(
                _inventory,
                new Uri("https://scim.example/scim/"),
                _ => true,
                (_, _) => true,
                (_, _) => true));
    }

    private sealed class Subscription : IScimSetFeedAuthority, IScimPublicationSubscriptions
    {
        private readonly SecurityKey _key;

        internal Subscription(
            SecurityKey key
        )
        {
            _key = key;
        }

        internal bool OfferUnbound { get; set; }

        internal bool OfferWork { get; set; }

        internal bool CoupleActive { get; set; }

        internal bool StrictFull { get; set; }

        internal bool NoticeOnly { get; set; }

        internal bool ConfirmActivation { get; set; }

        public Task<IReadOnlyList<ScimPublicationTarget>> ResolveSubscriptionsAsync(
            ScimPublicationChange change,
            CancellationToken cancellationToken
        )
        {
            List<ScimPublicationTarget> targets = [Target(FeedLab.AllFeed), Target(FeedLab.NarrowFeed)];
            if (OfferUnbound)
            {
                targets.Add(Target(FeedLab.UnboundFeed));
            }

            if (OfferWork)
            {
                targets.Add(Target(FeedLab.WorkFeed));
            }

            return Task.FromResult<IReadOnlyList<ScimPublicationTarget>>(targets);
        }

        public Task<ScimSetFeedGrant?> ResolveAsync(
            ClaimsPrincipal caller,
            string feedId,
            ScimSetFeedOperation operation,
            CancellationToken cancellationToken
        ) => Task.FromResult<ScimSetFeedGrant?>(Grant(feedId));

        internal static string Agreement(
            string feedId
        ) => "agreement-" + feedId;

        internal static ScimSetFeed Feed(
            string feedId
        ) => new(
            new ScimProvisioningScope("channels", "source", "publisher"),
            feedId,
            "one",
            "issuer",
            "audience",
            "r");

        private ScimSetFeedGrant Grant(
            string feedId
        ) => new(
            Feed(feedId),
            _key,
            PublisherCredentials: new SigningCredentials(_key, SecurityAlgorithms.EcdsaSha256));

        private ScimPublicationTarget Target(
            string feedId
        ) => new(
            Grant(feedId),
            Agreement(feedId),
            _ => true,
            (_, _) => true,
            _ => true,
            NoticeOnly
                ? ScimPublicationMode.Notice
                : StrictFull
                    ? ScimPublicationMode.Full
                    : ScimPublicationMode.FullWithNoticeFallback,
            StrictFull,
            ConfirmActivation
                ? new ScimConfirmedLifecycle(true, "activation-1")
                : null,
            CoupleActive);
    }
}
