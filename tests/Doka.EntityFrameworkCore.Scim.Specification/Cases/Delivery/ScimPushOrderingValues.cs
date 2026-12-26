using Doka.Scim.Protocol.Events;

namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimPushOrderingSpecification would exist once per server type; the cases share
// one instance of each value.
internal static class ScimPushOrderingValues
{
    internal static readonly ScimPushPolicy Wide = PushLab.Policy with { ReceiverLimit = 4 };

    internal static readonly ScimSetTransportOptions Lifetimes = new()
    {
        RecoveryWindow = TimeSpan.FromDays(2),
        ReceiverHold = TimeSpan.FromDays(1),
        ReceiverHoldPolicy = "recovery",
        HistoryLifetime = TimeSpan.FromDays(10),
    };

    internal static class PushLab
    {
        internal static readonly ScimSetFeed Feed = new(
            new ScimProvisioningScope("push-qualification", "source", "publisher"),
            "test",
            "one",
            "issuer",
            "audience",
            "gateway");

        internal static readonly ScimSetFeed Current = Feed with { DisclosureRevision = "new-fields" };

        internal static readonly ScimPushPolicy Policy = new("installation", "receiver", "one") { ReceiverLimit = 1 };

        internal static readonly ScimPushPolicy Regrouped = Policy with
        {
            InstallationId = "merged",
            ReceiverCapacityId = "new",
            PreviousInstallations = ["installation"],
            PreviousReceiverGroups = ["receiver"],
        };

        internal static readonly ScimSetItem First = new("create-user", [1], SubjectUri: "/Users/1")
        {
            CreatedResource = "1",
        };

        internal static readonly ScimSetItem Dependent = new("create-group", [2], SubjectUri: "/Groups/2")
        {
            Prerequisites = new ScimPushPrerequisites { Resources = ["1"] },
        };

        internal static readonly ScimSetItem Independent = new("independent", [3], SubjectUri: "/Devices/3");

        internal static readonly ScimSetItem Deletion = new("deletion", [5], SubjectUri: "/Users/1")
        {
            AnnouncesDeletion = true,
        };

        internal static readonly ScimSetItem Removal = new("removal", [6], SubjectUri: "/Users/1")
        {
            RemovesFromFeed = true,
        };

        // WHY: Poll holds an item without a subject behind every earlier open item; the lab item First stays open.
        internal static readonly ScimSetItem Received = new("later", [42], SubjectUri: "/Devices/42");

        internal static readonly Guid RepairEvidence = new("0f7e3b9a-4c21-4d8e-a6b5-91c2d3e4f5a6");

        internal static ScimSetPoll Acknowledgment { get; } = ScimSetPoll.Read(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    ack = Enumerable
                        .Range(0, 128)
                        .Select(index => index.ToString(CultureInfo.InvariantCulture))
                        .Append("later")
                        .Append("later")
                        .ToArray(),
                    setErrs = new Dictionary<string, object>(StringComparer.Ordinal)
                    {
                        ["LATER"] = new
                        {
                            err = "invalid_request",
                            description = "Invalid event",
                        },
                    },
                }));
    }
}
