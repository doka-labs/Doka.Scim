using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Scenarios;

public sealed partial class ScimCrossDomainJourneyTests
{
    // WHY: The stages are the steps of one delayed-notice journey in their original order; a test arranges the
    // journey up to the stage that precedes its own action.
    private enum NoticeStage
    {
        Created,
        BadgePrimed,
        Published,
        NoticeReceived,
        BadgeInvalidated,
        Acknowledged,
        StaleReadRefused,
        RenamedSilently,
        TransferRestored,
        BadgeRefreshed,
        TransferWithdrawn,
        StoredNameServed,
        ExpiredReadRefused,
        BadgeRecovered,
        BothPermitted,
    }

    private sealed class NoticeJourney : IAsyncDisposable
    {
        private static readonly TimeSpan s_maximumAge = TimeSpan.FromMinutes(3);
        private string? _noticeId;

        private NoticeJourney(
            ScimRegionalPeer peer,
            string id
        )
        {
            Peer = peer;
            Id = id;
            Resource = "Users/" + id;
            Badge = new RegionalDirectoryBadge(peer, Resource, s_maximumAge);
        }

        internal static DateTimeOffset Now => DateTimeOffset.UnixEpoch;
        internal static DateTimeOffset RefreshedAt => Now.AddSeconds(3);
        internal static DateTimeOffset LastValidInstant => RefreshedAt + s_maximumAge - TimeSpan.FromTicks(1);
        internal static DateTimeOffset ExpiresAt => RefreshedAt + s_maximumAge;
        internal ScimRegionalPeer Peer { get; }
        internal string Id { get; }
        internal string Resource { get; }
        internal RegionalDirectoryBadge Badge { get; }

        internal string OtherId
        {
            get => field ?? throw new InvalidOperationException("OtherId is read before the scenario sets it.");
            private set;
        }

        internal string Subject
        {
            get => field ?? throw new InvalidOperationException("Subject is read before the scenario sets it.");
            private set;
        }

        public ValueTask DisposeAsync() => Peer.DisposeAsync();

        internal static async Task<NoticeJourney> ArrangeAsync(
            NoticeStage stage,
            CancellationToken cancellationToken
        )
        {
            var peer = await StartPeerAsync(cancellationToken);
            peer.PermitNotice = false;
            var created = await CreateUserAsync(peer, Fixture(), cancellationToken);
            var journey = new NoticeJourney(
                peer,
                Assert
                    .IsType<JsonNode>(created["id"], exactMatch: false)
                    .GetValue<string>());

            for (var next = NoticeStage.BadgePrimed; next <= stage; next++)
            {
                await journey.AdvanceAsync(next, cancellationToken);
            }

            return journey;
        }

        internal Task<HttpResponseMessage> AcknowledgeAsync(
            CancellationToken cancellationToken
        ) => Peer.SendAsync(
            "region-a",
            HttpMethod.Post,
            "Events/subscriptions/Poll",
            new JsonObject
            {
                ["ack"] = new JsonArray(_noticeId),
                ["maxEvents"] = 0,
                ["returnImmediately"] = true,
            },
            cancellationToken);

        private async Task AdvanceAsync(
            NoticeStage stage,
            CancellationToken cancellationToken
        )
        {
            switch (stage)
            {
                case NoticeStage.BadgePrimed:
                    await Badge.ReadAsync(Now, cancellationToken);
                    break;
                case NoticeStage.Published:
                    var another = Fixture();
                    another["userName"] = "unrelated";
                    OtherId = Assert
                        .IsType<JsonNode>(
                            (await CreateUserAsync(Peer, another, cancellationToken))["id"],
                            exactMatch: false)
                        .GetValue<string>();

                    Peer.SelectedSubject = Id;
                    Peer.PermitTransfer = false;
                    Peer.PermitNotice = true;
                    await RenameAsync(Peer, Resource, "Published", cancellationToken);
                    break;
                case NoticeStage.NoticeReceived:
                    await ReceiveNoticeAsync(cancellationToken);
                    break;
                case NoticeStage.BadgeInvalidated:
                    Badge.Invalidate();
                    await Badge.ReadAsync(Now.AddSeconds(1), cancellationToken);
                    break;
                case NoticeStage.Acknowledged:
                    using (var ack = await AcknowledgeAsync(cancellationToken))
                    {
                        ack.EnsureSuccessStatusCode();
                    }

                    break;
                case NoticeStage.StaleReadRefused:
                    await Badge.ReadAsync(Now.AddSeconds(2), cancellationToken);
                    break;
                case NoticeStage.RenamedSilently:
                    Peer.PermitNotice = false;
                    await RenameAsync(Peer, Resource, "After notification", cancellationToken);
                    break;
                case NoticeStage.TransferRestored:
                    Peer.PermitTransfer = true;
                    Peer.PermitDepartment = true;
                    break;
                case NoticeStage.BadgeRefreshed:
                    await Badge.ReadAsync(RefreshedAt, cancellationToken);
                    break;
                case NoticeStage.TransferWithdrawn:
                    Peer.PermitTransfer = false;
                    break;
                case NoticeStage.StoredNameServed:
                    await Badge.ReadAsync(LastValidInstant, cancellationToken);
                    break;
                case NoticeStage.ExpiredReadRefused:
                    await Badge.ReadAsync(ExpiresAt, cancellationToken);
                    break;
                case NoticeStage.BadgeRecovered:
                    Peer.PermitTransfer = true;
                    await Badge.ReadAsync(ExpiresAt, cancellationToken);
                    break;
                case NoticeStage.BothPermitted:
                    Peer.PermitNotice = true;
                    await RenameAsync(Peer, Resource, "Both permitted", cancellationToken);
                    break;
                case NoticeStage.Created:
                default:
                    throw new ArgumentOutOfRangeException(nameof(stage), stage, null);
            }
        }

        private async Task ReceiveNoticeAsync(
            CancellationToken cancellationToken
        )
        {
            using var notification = await PollAsync(Peer, "region-a", cancellationToken);
            var original = Assert
                .IsType<JsonNode>((await BodyAsync(notification, cancellationToken))["sets"], exactMatch: false)
                .AsObject()
                .Single();

            var claims = await ScimSetCodec.VerifyAsync(
                Assert
                    .IsType<JsonNode>(original.Value, exactMatch: false)
                    .GetValue<string>(),
                "publisher",
                "region-a",
                Peer.VerificationKey);

            _noticeId = original.Key;
            Subject = Assert.IsType<string>(
                claims
                    .GetProperty("sub_id")
                    .GetProperty("uri")
                    .GetString(),
                exactMatch: false);
        }
    }
}
