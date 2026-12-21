using Doka.AspNetCore.Scim.Events;
using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private sealed class ImportClock : TimeProvider
    {
        private readonly DateTimeOffset _observation;

        public ImportClock(
            DateTimeOffset observation
        )
        {
            _observation = observation;
        }

        public override DateTimeOffset GetUtcNow() => _observation;
    }

    private sealed class CsvSubscriptions : IScimPublicationSubscriptions
    {
        private static readonly ScimServiceCapabilities s_all = Catalog(true);
        private static readonly ScimServiceCapabilities s_notice = Catalog(false);
        private readonly Authority _authority;
        private volatile bool _full = true;

        public CsvSubscriptions(
            Authority authority
        )
        {
            _authority = authority;
        }

        internal ScimServiceCapabilities Capabilities => _full
            ? s_all
            : s_notice;

        public async Task<IReadOnlyList<ScimPublicationTarget>> ResolveSubscriptionsAsync(
            ScimPublicationChange change,
            CancellationToken cancellationToken
        )
        {
            if (change.Scope.TenantId != "tenant"
                || change.Scope.SourceId != "source"
                || change.Method is not ("POST" or "PATCH"))
            {
                return [];
            }

            List<ScimPublicationTarget> targets = [];
            foreach (var mode in new[] { ScimPublicationMode.Full, ScimPublicationMode.Notice })
            {
                if (mode == ScimPublicationMode.Full
                    && !_full)
                {
                    continue;
                }

                var feed = mode == ScimPublicationMode.Full
                    ? "full"
                    : "notice";

                var grant = Assert.IsType<ScimSetFeedGrant>(
                    await _authority.ResolveAsync(
                        Authority.Principal("original"),
                        feed,
                        ScimSetFeedOperation.Publish,
                        cancellationToken),
                    exactMatch: false);

                targets.Add(
                    new ScimPublicationTarget(
                        grant with
                        {
                            PublisherCredentials = new SigningCredentials(
                                _authority.Key,
                                SecurityAlgorithms.EcdsaSha256),
                        },
                        "source-fields",
                        _ => true,
                        (_, _) => true,
                        _ => true,
                        mode));
            }

            return targets;
        }

        internal void DisableFull() => _full = false;

        private static ScimServiceCapabilities Catalog(
            bool full
        )
        {
            List<string> uris =
            [
                "urn:ietf:params:scim:event:prov:create:notice", "urn:ietf:params:scim:event:prov:patch:notice",
                ScimEventUris.AsyncResponse,
            ];

            if (full)
            {
                uris.AddRange(
                    ["urn:ietf:params:scim:event:prov:create:full", "urn:ietf:params:scim:event:prov:patch:full"]);
            }

            return new ScimServiceCapabilities(
                [new ScimAuthenticationScheme("test", "Test", "Test authentication.")],
                patch: true,
                filter: true,
                etag: true,
                bulkMaxOperations: 10,
                bulkMaxPayloadSize: 16384,
                asyncRequest: "request",
                eventUris: uris);
        }
    }
}
