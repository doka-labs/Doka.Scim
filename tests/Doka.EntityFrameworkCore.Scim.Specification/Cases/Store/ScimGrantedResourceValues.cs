namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimGrantedResourceSpecification would exist once per server type; the cases share
// one instance of each value.
internal static class ScimGrantedResourceValues
{
    internal static readonly string[] CommittedSourceNames = ["first", "second", "second", "second"];
}
