using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Protocol.Bulk;

namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkPartResultTests
{
    private static ScimProviderTestPolicy Omitting() => new()
    {
        BulkOptions = new ScimBulkOptions { IncludeSuccessResponses = false },
    };

    private static async Task<string> CreateAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    )
    {
        var user = await host.CreateUserAsync("subject", cancellationToken);
        return Assert.IsType<string>(Text(user, "id"), exactMatch: false);
    }

    private static async Task ArrangeNoContentPatchAsync(
        ScimProviderTestHost host,
        string id,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Patch,
            new Uri(ScimProviderTestHost.BasePath + "/Users/" + id, UriKind.Relative));

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "client");
        request.Content = new StringContent(
            """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
            + """{"op":"replace","path":"nickName","value":"Nick"}]}""",
            Encoding.UTF8,
            "application/scim+json");

        using var response = await host.Client.SendAsync(request, cancellationToken);
        if (response.StatusCode != HttpStatusCode.NoContent)
        {
            throw new InvalidOperationException("The arranged single PATCH returned " + response.StatusCode + ".");
        }
    }

    private static Task<JsonElement> BulkAsync(
        ScimProviderTestHost host,
        string operations,
        CancellationToken cancellationToken
    ) => host.ReadAsync(HttpMethod.Post, "/Bulk", HttpStatusCode.OK, cancellationToken, Envelope(operations));

    private static string Envelope(
        string operations
    ) => $$"""{"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[{{operations}}]}""";

    private static string Patch(
        string id,
        string attribute,
        string value,
        string? version
    ) => $$$"""
        {"method":"PATCH","path":"/Users/{{{id}}}"{{{VersionMember(version)}}},
        "data":{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace",
        "path":"{{{attribute}}}","value":"{{{value}}}"}]}}
        """;

    private static string VersionMember(
        string? version
    ) => version is null
        ? ""
        : ",\"version\":" + JsonSerializer.Serialize(version);

    private static string Replace(
        string id,
        string userName,
        string additionalMembers
    ) => $$$"""
        {"method":"PUT","path":"/Users/{{{id}}}","data":{"schemas":["{{{UserSchema}}}"],
        "userName":"{{{userName}}}"{{{additionalMembers}}}}}
        """;

    private static string Delete(
        string id
    ) => $$"""{"method":"DELETE","path":"/Users/{{id}}"}""";

    private static string[] Members(
        JsonElement element
    ) => element
        .EnumerateObject()
        .Select(member => member.Name)

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static string?[] Statuses(
        JsonElement operations
    ) => operations
        .EnumerateArray()
        .Select(operation => Text(operation, "status"))

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static string?[] Methods(
        JsonElement operations
    ) => operations
        .EnumerateArray()
        .Select(operation => Text(operation, "method"))

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static string? Text(
        JsonElement element,
        string name
    ) => element.TryGetProperty(name, out var value)
        ? value.GetString()
        : null;
}
