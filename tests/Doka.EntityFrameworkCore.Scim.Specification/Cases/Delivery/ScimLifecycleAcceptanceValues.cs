using Doka.Scim.Protocol.Events;

namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimLifecycleAcceptanceSpecification would exist once per server type; the cases
// share one instance of each value.
internal static class ScimLifecycleAcceptanceValues
{
    internal static class ParallelAcceptance
    {
        internal static readonly ScimApplicationEffect Effect = new(
            "t",
            "s",
            "app",
            "link",
            "signal",
            "/Users/1",
            "txn",
            "r4",
            1,
            2,
            1,
            1,
            true,
            new DateTimeOffset(
                2026,
                1,
                2,
                3,
                4,
                5,
                TimeSpan.Zero));

        internal static ScimSetFeed Feed { get; } = new(
            new ScimProvisioningScope("t", "s", "actor"),
            "feed",
            "incarnation",
            "issuer",
            "audience",
            "receiver");
    }
}
