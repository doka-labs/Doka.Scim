using Doka.AspNetCore.Scim.Events;
using Doka.Scim.Protocol.Events;
using Microsoft.IdentityModel.Tokens;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimChannelFeedSpecification<TServer>
{
    private sealed class Subscription : IScimSetFeedAuthority, IScimPublicationSubscriptions,
        IScimPublicationCorrectionAuthority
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

        /// <summary>Gets or sets the form of every publication, or null for the form of the other switches.</summary>
        internal ScimPublicationMode? Mode { get; set; }

        internal string? WithheldField { get; set; }

        internal bool Corrects { get; set; }

        internal bool ManualOnly { get; set; }

        internal bool RecoveryWithdrawn { get; set; }

        internal Action? Corrected { get; set; }

        internal ConcurrentDictionary<string, ScimApplicationEffect> Effects { get; } = new(StringComparer.Ordinal);

        // WHY: The tests start each recovery themselves, so the worker of the host has no feed to recover.
        public Task<IReadOnlyList<ScimPublicationRecoveryFeed>> ActiveAsync(
            CancellationToken cancellationToken
        ) => Task.FromResult<IReadOnlyList<ScimPublicationRecoveryFeed>>([]);

        public Task<ScimPublicationCorrection?> AuthorizeAsync(
            ScimSetFeedGrant feed,
            ScimPublicationBlock block,
            ClaimsPrincipal caller,
            bool manual,
            CancellationToken cancellationToken
        )
        {
            Corrected?.Invoke();

            return Task.FromResult(
                Corrects
                    ? new ScimPublicationCorrection(
                        block.Agreement,
                        block.Agreement + "-corrected",
                        block.Transaction,
                        _ => true,
                        RequiresManualRelease: ManualOnly)
                    : null);
        }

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
        ) => Task.FromResult(
            operation == ScimSetFeedOperation.Recover && RecoveryWithdrawn
                ? null
                : Grant(feedId));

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
        ) => new(Feed(feedId), _key, PublisherCredentials: new SigningCredentials(_key, SecurityAlgorithms.EcdsaSha256))
        {
            ReadConfirmedEffect = (signal, _) => Task.FromResult(Effects.GetValueOrDefault(signal)),
        };

        private ScimPublicationTarget Target(
            string feedId
        ) => new(
            Grant(feedId),
            Agreement(feedId),
            _ => true,
            (_, field) => field != WithheldField,
            _ => true,
            Mode
            ?? (NoticeOnly
                ? ScimPublicationMode.Notice
                : StrictFull
                    ? ScimPublicationMode.Full
                    : ScimPublicationMode.FullWithNoticeFallback),
            StrictFull,
            ConfirmActivation
                ? new ScimConfirmedLifecycle(true, "activation-1")
                : null,
            CoupleActive);
    }
}
