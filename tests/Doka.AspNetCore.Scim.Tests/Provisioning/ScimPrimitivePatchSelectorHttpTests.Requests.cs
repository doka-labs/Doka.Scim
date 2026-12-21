using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimPrimitivePatchSelectorHttpTests
{
    private static Task<ScimProviderTestHost> StartAsync(
        CancellationToken cancellationToken
    )
    {
        var policy = new ScimProviderTestPolicy
        {
            MountedTypes = [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group, s_badge],
        };

        policy.ProvisionedTypes.Add("Badge");

        return ScimProviderTestHost.StartAsync(policy, cancellationToken);
    }

    private static async Task<(string Id, string Stored)> CreateAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    )
    {
        var created = await host.ReadAsync(
            HttpMethod.Post,
            "/Badges",
            HttpStatusCode.Created,
            cancellationToken,
            StoredBadge);

        var id = Assert.IsType<string>(
            created
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        var stored = await host.ReadAsync(HttpMethod.Get, "/Badges/" + id, HttpStatusCode.OK, cancellationToken);

        return (id, stored.GetRawText());
    }

    private static async Task<JsonElement> BulkPatchAsync(
        ScimProviderTestHost host,
        string id,
        string operation,
        CancellationToken cancellationToken
    )
    {
        var part = $$"""{"method":"PATCH","path":"/Badges/{{id}}","data":{{Patch(operation)}}}""";
        var body = $$"""{"schemas":["{{BulkSchema}}"],"Operations":[{{part}}]}""";

        var reply = await host.ReadAsync(HttpMethod.Post, "/Bulk", HttpStatusCode.OK, cancellationToken, body);

        return reply
            .GetProperty("Operations")[0];
    }

    private static string Patch(
        string operation
    ) => $$"""{"schemas":["{{PatchSchema}}"],"Operations":[{{operation}}]}""";

    private static string? Tags(
        JsonElement badge
    ) => badge.TryGetProperty("tags", out var tags)
        ? tags.GetRawText()
        : null;

    private static void AssertError(
        JsonElement error,
        string scimType,
        string detail
    )
    {
        Assert.Equal(
            "400",
            error
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            scimType,
            error
                .GetProperty("scimType")
                .GetString());

        Assert.Equal(
            detail,
            error
                .GetProperty("detail")
                .GetString());
    }
}
