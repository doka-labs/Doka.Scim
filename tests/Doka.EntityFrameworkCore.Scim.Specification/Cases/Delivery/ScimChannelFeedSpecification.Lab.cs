using Doka.AspNetCore.Scim;
using Doka.AspNetCore.Scim.Events;
using Doka.EntityFrameworkCore.Scim.Specification.Infrastructure;
using Doka.Scim.Protocol.Admission;
using Doka.Scim.Protocol.Async;
using Doka.Scim.Protocol.Conditions;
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
        private readonly ScimSteppedClock _clock = new();
        private readonly ScimAdapterHost _host;

        private readonly IInterceptor? _interceptor;
        private readonly ScimProvisioningScope _inventory = new("channels", "source", "client");
        private readonly ScimRetainedKeyRing _keys = new();
        private readonly ECDsa _signer;
        private readonly Subscription _subscription;
        private ServiceProvider _provider;

        private FeedLab(
            ScimAdapterHost host,
            IInterceptor? interceptor,
            CancellationToken cancellationToken
        )
        {
            _host = host;
            _interceptor = interceptor;
            _cancellationToken = cancellationToken;
            _signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            Key = new ECDsaSecurityKey(_signer);
            _subscription = new Subscription(Key);
            _provider = Build();
            Fields = _provider
                .GetRequiredService<ScimChannelRegistry>()
                .FieldsOf("channels");
        }

        private static ScimResourceTypeDefinition User => ScimIdentityResourceTypes.User;

        private ECDsaSecurityKey Key { get; }

        private IScimChannelFields Fields { get; }

        /// <summary>Gets the scope of channel all, which writes every field.</summary>
        internal ScimProvisioningScope Writer => _inventory.WithChannel("all", Fields);

        /// <summary>Gets the scope of channel narrow, which reads neither the title nor the activation.</summary>
        internal ScimProvisioningScope Narrow => _inventory.WithChannel("narrow", Fields);

        /// <summary>Gets the scope of channel lead, whose values outrank those of every other channel.</summary>
        internal ScimProvisioningScope Lead => _inventory.WithChannel("lead", Fields);

        /// <summary>
        ///     Gets the scope of channel guarded, which reads every field and writes only the nickname and the value
        ///     and type of an email.
        /// </summary>
        internal ScimProvisioningScope Guarded => _inventory
            .WithWritePolicy((schema, path) => Fields.CanWrite("guarded", User, schema, path))
            .WithChannel("guarded", Fields);

        public async ValueTask DisposeAsync()
        {
            await _provider.DisposeAsync();
            _signer.Dispose();
            await _host.DisposeAsync();
        }

        /// <summary>Builds the services of one publisher process over the shared store, keys and agreements.</summary>
        private ServiceProvider Build()
        {
            var services = new ServiceCollection();
            services.AddScimTestBudget();
            services.AddLogging();
            services.AddDbContext<ScimAdapterContext>(builder =>
            {
                _host.ConfigureFixture(builder);
                if (_interceptor is not null)
                {
                    builder.AddInterceptors(_interceptor);
                }
            });

            services.AddScimResourceStore<ScimAdapterContext>();
            services.AddSingleton<TimeProvider>(_clock);
            services.AddSingleton<IDataProtectionProvider>(_keys);
            services.AddSingleton<IScimPublicationCorrectionAuthority>(_subscription);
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
                    .Add(Channel("lead", Leading()))
                    .Add(
                        Channel(
                            "guarded",
                            Guards(),
                            operations: ScimChannelOperations.Read | ScimChannelOperations.Patch))
                    .AddFeed(AllFeed, "all")
                    .AddFeed(NarrowFeed, "narrow")
                    .AddFeed(WorkFeed, "work"));

            services.AddScimProvider();

            return services.BuildServiceProvider();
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
            CancellationToken cancellationToken,
            IInterceptor? interceptor = null
        )
        {
            var host = await ScimAdapterHost.StartAsync(database, cancellationToken);

            return new FeedLab(host, interceptor, cancellationToken);
        }

        internal Task<string> CreateAsync(
            string body
        ) => CreateAsync(Writer, body);

        internal async Task<string> CreateAsync(
            ScimProvisioningScope writer,
            string body
        )
        {
            await using var scope = _provider.CreateAsyncScope();
            var created = await scope
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .CreateAsync(
                    writer,
                    User,
                    ScimResourceInputValidator.Parse(Encoding.UTF8.GetBytes(body), User),
                    _cancellationToken);

            return ScimChannelHarness.Id(created);
        }

        internal Task PatchAsync(
            string id,
            string patch
        ) => PatchAsync(Writer, id, patch);

        internal async Task PatchAsync(
            ScimProvisioningScope writer,
            string id,
            string patch
        )
        {
            await using var scope = _provider.CreateAsyncScope();
            await scope
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .PatchAsync(
                    writer,
                    User,
                    id,
                    ScimPatchParser.Parse(Encoding.UTF8.GetBytes(patch), User),
                    null,
                    _cancellationToken);
        }

        internal async Task ReplaceAsync(
            ScimProvisioningScope writer,
            string id,
            string body
        )
        {
            await using var scope = _provider.CreateAsyncScope();
            await scope
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .ReplaceAsync(
                    writer,
                    User,
                    id,
                    ScimResourceInputValidator.Parse(Encoding.UTF8.GetBytes(body), User),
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

        /// <summary>Reads the user as a SCIM client of the channel, limited to the fields it may read.</summary>
        internal async Task<JsonElement> ReadAsClientAsync(
            ScimProvisioningScope reader,
            string id
        )
        {
            await using var scope = _provider.CreateAsyncScope();
            var outcome = await ScimChannelHarness.ExecuteAsync(
                scope.ServiceProvider,
                reader,
                ScimHttpMethods.Get,
                id,
                string.Empty,
                ScimConditionFields.None,
                _cancellationToken);

            var representation = outcome.Representation
                ?? throw new InvalidOperationException("The read returned no representation.");

            return JsonElement.Parse(representation.Body);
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

        /// <summary>Replaces the publisher process; the store, the keys and the agreements stay.</summary>
        internal async Task RestartAsync()
        {
            await _provider.DisposeAsync();
            _provider = Build();
        }

        internal void Advance(
            TimeSpan by
        ) => _clock.Advance(by);

        /// <summary>Sets the form in which the following changes reach both feeds.</summary>
        internal void Publish(
            ScimPublicationMode mode,
            bool strict = false
        )
        {
            _subscription.Mode = mode;
            _subscription.StrictFull = strict;
        }

        /// <summary>
        ///     Keeps the value of the title from both feeds. A feed may still learn that the title changed, so a change
        ///     of it has a Notice but no Full form.
        /// </summary>
        internal void WithholdTheTitle() => _subscription.WithheldField = "title";

        /// <summary>Lets the recovery of a feed release its blocks as notices.</summary>
        internal void AllowCorrection(
            bool manualOnly
        )
        {
            _subscription.Corrects = true;
            _subscription.ManualOnly = manualOnly;
        }

        /// <summary>Runs an action whenever the recovery resolved the correction of a block.</summary>
        internal void OnCorrection(
            Action action
        ) => _subscription.Corrected = action;

        /// <summary>Lets the application confirm an effect, as its own database does after a commit there.</summary>
        internal void Confirm(
            ScimApplicationEffect effect
        ) => _subscription.Effects[effect.Signal] = effect;

        internal async Task<string> SignalAsync(
            string signal
        )
        {
            await using var scope = _provider.CreateAsyncScope();

            return await scope
                .ServiceProvider
                .GetRequiredService<ScimSetFeedService>()
                .PublishConfirmedLifecycleAsync(
                    new ClaimsPrincipal(new ClaimsIdentity("fixture")),
                    AllFeed,
                    signal,
                    _cancellationToken);
        }

        internal void WithdrawRecovery() => _subscription.RecoveryWithdrawn = true;

        internal async Task<int> ResumeAsync(
            string feedId,
            bool manual
        )
        {
            await using var scope = _provider.CreateAsyncScope();

            return await scope
                .ServiceProvider
                .GetRequiredService<ScimPublicationRecovery>()
                .ResumeAsync(new ClaimsPrincipal(new ClaimsIdentity("fixture")), feedId, manual, _cancellationToken);
        }

        internal async Task<IReadOnlyList<ScimPublicationBlock>> BlocksAsync(
            string feedId
        )
        {
            await using var scope = _provider.CreateAsyncScope();

            return await scope
                .ServiceProvider
                .GetRequiredService<IScimSetStore>()
                .BlocksAsync(Subscription.Feed(feedId), 10, null, _cancellationToken);
        }

        internal async Task ReplaceAsync(
            string id,
            string body
        )
        {
            await using var scope = _provider.CreateAsyncScope();
            await scope
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .ReplaceAsync(
                    Writer,
                    User,
                    id,
                    ScimResourceInputValidator.Parse(Encoding.UTF8.GetBytes(body), User),
                    null,
                    _cancellationToken);
        }

        /// <summary>Reads a user as the writer sees it.</summary>
        internal Task<ScimResourceSnapshot> ReadAsync(
            string id
        ) => GetAsync(Writer, id);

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

                claims.Add(ScimSetCodec.Verify(original, feed.Issuer, feed.Audience, Key));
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

        private static ScimChannelResourceGrant Leading()
        {
            var full = ScimTestChannels.Full(User);

            return new ScimChannelResourceGrant(
                User.Name,
                full.Read,
                full.Write,
                full.Write.ToDictionary(path => path, _ => 1, StringComparer.Ordinal));
        }

        private static ScimChannelResourceGrant Guards()
        {
            string[] write = ["nickName", "emails.value", "emails.type"];

            return new ScimChannelResourceGrant(
                User.Name,
                ScimTestChannels.Full(User)
                    .Read,
                write,
                write.ToDictionary(path => path, _ => 0, StringComparer.Ordinal));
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
}
