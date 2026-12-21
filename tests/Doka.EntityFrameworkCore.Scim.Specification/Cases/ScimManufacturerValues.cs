namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimManufacturerSpecification would exist once per server type; the cases share
// one instance of each value.
internal static class ScimManufacturerValues
{
    internal static readonly string[] DefaultNames = ["omitted", "explicitFalse", "explicitTrue", "wifi", "marked"];
}
