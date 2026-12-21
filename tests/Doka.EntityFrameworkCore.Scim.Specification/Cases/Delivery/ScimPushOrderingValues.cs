using Doka.Scim.Protocol.Events;

namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimPushOrderingSpecification would exist once per server type; the cases share
// one instance of each value.
internal static class ScimPushOrderingValues
{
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

        internal static readonly ScimSetItem Received = new("later", [42]);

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
