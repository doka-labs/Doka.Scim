namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimPatchSelectorConcurrentWriteSpecification would exist once per server type;
// the cases share one instance of each value.
internal static class ScimPatchSelectorConcurrentWriteValues
{
    /// <summary>The stored codes once only the removal committed.</summary>
    internal static readonly string[] RemovedCodes = ["ab", "AB"];

    /// <summary>The stored codes once the replacement committed after the removal.</summary>
    internal static readonly string[] BothCodes = ["ab", "x"];
}
