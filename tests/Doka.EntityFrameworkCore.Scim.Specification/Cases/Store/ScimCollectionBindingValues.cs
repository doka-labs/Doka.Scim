namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimCollectionBindingSpecification would exist once per server type; the cases
// share one instance of each value.
internal static class ScimCollectionBindingValues
{
    internal static class CollectionBinding
    {
        internal static ScimProvisioningScope Scope { get; } = new("tenant", "fixture", "writer");

        /// <summary>Gets the inventory whose only resource moves from the left to the right endpoint.</summary>
        internal static ScimProvisioningScope Moving { get; } = new("tenant", "moving", "writer");
    }
}
