namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkJourneyTests
{
    private const string OperationsMember = "Operations";
    private static readonly string[] s_bulkSchemas = ["urn:ietf:params:scim:api:messages:2.0:BulkRequest"];
    private static readonly string[] s_patchSchemas = [ScimMessageUris.PatchOp];
    private static readonly string[] s_createdOnce = ["201"];
    private static readonly string[] s_createdTwice = ["201", "201"];
    private static readonly string[] s_updatedOnce = ["200"];
    private static readonly string[] s_updatedTwice = ["200", "200"];
    private static readonly string[] s_badRequestOnce = ["400"];
    private static readonly ScimProvisioningScope s_owner = new("one", "source", "actor");

    private static string? Text(
        JsonElement element,
        string name
    ) => element
        .GetProperty(name)
        .GetString();

    private static string ResourceId(
        JsonElement operation
    ) => operation
            .GetProperty("response")
            .GetProperty("id")
            .GetString()
        ?? throw new InvalidOperationException("The bulk operation carries no resource id.");

    private static string?[] Statuses(
        JsonElement operations
    ) => operations
        .EnumerateArray()
        .Select(operation => Text(operation, "status"))

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();
}
