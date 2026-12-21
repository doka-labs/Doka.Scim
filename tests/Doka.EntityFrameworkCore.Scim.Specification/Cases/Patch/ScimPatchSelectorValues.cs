namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic ScimPatchSelectorSpecification would exist once per server type; the cases share
// one instance of each value.
internal static class ScimPatchSelectorValues
{
    private const string PatchSchema = "urn:ietf:params:scim:api:messages:2.0:PatchOp";

    internal const string Marks = "urn:example:marks";

    internal const string Ext = Marks + ":";

    internal static string Patch(
        params string[] operations
    ) => $$"""{"schemas":["{{PatchSchema}}"],"Operations":[{{string.Join(',', operations)}}]}""";

    internal static string Operation(
        string action,
        string path,
        string? value
    ) => value is null
        ? $$"""{"op":"{{action}}","path":{{JsonSerializer.Serialize(path)}}}"""
        : $$"""{"op":"{{action}}","path":{{JsonSerializer.Serialize(path)}},"value":{{value}}}""";

    internal static class SelectorRace
    {
        internal static readonly string Removal = Patch(Operation("remove", Ext + "codes[value eq \"Ab\"]", null));

        internal static readonly string Replacement =
            Patch(Operation("replace", Ext + "codes[value eq \"AB\"]", "\"x\""));
    }
}
