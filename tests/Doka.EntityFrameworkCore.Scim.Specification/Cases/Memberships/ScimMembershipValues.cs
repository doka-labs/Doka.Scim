namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimMembershipSpecification would exist once per server type; the cases share one
// instance of each value.
internal static class ScimMembershipValues
{
    internal static readonly ScimResourceTypeDefinition EscapedStaff = new(
        "User",
        "/%53taff%3aPeople",
        ScimIdentityResourceTypes.User.BaseSchema);

    internal static readonly Dictionary<string, ScimResourceTypeDefinition> DeviceTypes = new(StringComparer.Ordinal)
    {
        ["Device"] = ScimDeviceResourceTypes.Device,
        ["EndpointApp"] = ScimDeviceResourceTypes.EndpointApp,
    };

    internal static ScimResourceTypeDefinition User => ScimIdentityResourceTypes.User;

    internal static ScimResourceTypeDefinition Group => ScimIdentityResourceTypes.Group;

    internal static class MemberTypeLab
    {
        internal static readonly ScimResourceTypeDefinition Upper = new(
            "Badge",
            "/StaffBadges",
            ScimIdentitySchemas.User);

        internal static readonly ScimResourceTypeDefinition Lower = new(
            "badge",
            "/GuestBadges",
            ScimIdentitySchemas.User);

        internal static readonly ScimResourceTypeDefinition Team = new("Team", "/Teams", Group.BaseSchema);

        private static readonly Uri s_serviceBase = new("https://scim.example/scim/v2/");

        /// <summary>A source whose members may only reference teams and users.</summary>
        internal static ScimProvisioningScope Limited { get; } = new(
            "tenant",
            "feed",
            "actor",
            serviceBase: s_serviceBase,
            referenceTypes: [Team, User]);

        /// <summary>A source without a reference type restriction.</summary>
        internal static ScimProvisioningScope Enabled { get; } = new(
            "tenant",
            "enabled",
            "actor",
            serviceBase: s_serviceBase);
    }
}
