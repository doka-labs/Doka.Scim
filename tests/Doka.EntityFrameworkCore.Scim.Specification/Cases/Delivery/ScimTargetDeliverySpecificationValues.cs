namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimTargetDeliverySpecification would exist once per server type; the cases share
// one instance of each value.
internal static class ScimTargetDeliverySpecificationValues
{
    internal static readonly ScimDeliveryBacklog EmptyBacklog = new(0, 0, 0, 0, 0, null);
}
