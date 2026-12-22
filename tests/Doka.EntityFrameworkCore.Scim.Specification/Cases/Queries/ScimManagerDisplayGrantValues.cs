namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimManagerDisplayGrantSpecification would exist once per server type; the cases
// share one instance of each value.
internal static class ScimManagerDisplayGrantValues
{
    internal static readonly Dictionary<string, Func<string, string>> VersionArguments = new(StringComparer.Ordinal)
    {
        ["sw"] = tag => tag[..32],
        ["co"] = tag => tag.Substring(54, 25),
        ["ew"] = tag => tag[^14..],
        ["gt"] = tag => tag,
        ["ge"] = tag => tag,
        ["lt"] = tag => tag,
        ["le"] = tag => tag,
    };

    internal static class DisplayLab
    {
        internal static readonly string Enterprise = ScimIdentitySchemas.EnterpriseUser.Id;

        internal static readonly ScimResourceTypeDefinition User = ScimIdentityResourceTypes.User;

        internal static readonly Uri Root = new("https://example.test/scim/v2/");

        internal static readonly string Path = Enterprise + ":manager.displayName";

        internal static readonly ScimProvisioningScope Scope = new(
            "qualification",
            "manager-directory",
            "reader",
            serviceBase: Root,
            referenceTypes: [User, ScimIdentityResourceTypes.Group]);

        internal static readonly
            Dictionary<bool, Func<IEnumerable<KeyValuePair<string, string>>, IComparer<string>,
                IOrderedEnumerable<KeyValuePair<string, string>>>> VersionOrders = new()
            {
                [false] = (versions, comparer) => versions.OrderBy(item => item.Value, comparer),
                [true] = (versions, comparer) => versions.OrderByDescending(item => item.Value, comparer),
            };
    }
}
