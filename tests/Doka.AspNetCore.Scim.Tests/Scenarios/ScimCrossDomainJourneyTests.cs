namespace Doka.AspNetCore.Scim.Tests.Scenarios;

public sealed partial class ScimCrossDomainJourneyTests
{
    private static JsonObject Fixture() => Assert
        .IsType<JsonNode>(
            JsonNode.Parse(
                """
                {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User",
                "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User"],
                 "userName":"person-37","displayName":"First",
                 "name":{"givenName":"Ada","familyName":"Private-Family"},
                 "emails":[{"value":"work@example.invalid","type":"work"},
                 {"value":"home@example.invalid","type":"home"}],
                 "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User":{"employeeNumber":"Private-Identifier",
                 "department":"Engineering"}}
                """),
            exactMatch: false)
        .AsObject();

    private static JsonObject Poll() => new()
    {
        ["maxEvents"] = 50,
        ["returnImmediately"] = true,
    };

    private static async Task<ScimRegionalPeer> StartPeerAsync(
        CancellationToken cancellationToken
    )
    {
        var peer = new ScimRegionalPeer();
        await peer.StartAsync(cancellationToken);

        return peer;
    }

    private static async Task<JsonObject> BodyAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken
    ) => Assert
        .IsType<JsonNode>(
            JsonNode.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken)),
            exactMatch: false)
        .AsObject();

    private static Task<HttpResponseMessage> PostUserAsync(
        ScimRegionalPeer peer,
        JsonObject user,
        CancellationToken cancellationToken
    ) => peer.SendAsync("owner", HttpMethod.Post, "Users", user, cancellationToken);

    private static async Task<JsonObject> CreateUserAsync(
        ScimRegionalPeer peer,
        JsonObject user,
        CancellationToken cancellationToken
    )
    {
        using var created = await PostUserAsync(peer, user, cancellationToken);
        created.EnsureSuccessStatusCode();

        return await BodyAsync(created, cancellationToken);
    }

    private static async Task<string> CreateUserPathAsync(
        ScimRegionalPeer peer,
        CancellationToken cancellationToken
    ) => PathOf(await CreateUserAsync(peer, Fixture(), cancellationToken));

    private static string PathOf(
        JsonObject user
    ) => "Users/"
        + Assert
            .IsType<JsonNode>(user["id"], exactMatch: false)
            .GetValue<string>();

    private static async Task<JsonObject> ReadJsonAsync(
        ScimRegionalPeer peer,
        string actor,
        string path,
        CancellationToken cancellationToken
    )
    {
        using var read = await peer.GetAsync(actor, path, cancellationToken);
        return await BodyAsync(read, cancellationToken);
    }

    private static async Task<JsonObject> ExportAsync(
        ScimRegionalPeer peer,
        string actor,
        string path,
        CancellationToken cancellationToken
    )
    {
        var portable = await ReadJsonAsync(peer, actor, path, cancellationToken);
        portable.Remove("id");
        portable.Remove("meta");

        return portable;
    }

    private static Task<HttpResponseMessage> PollAsync(
        ScimRegionalPeer peer,
        string actor,
        CancellationToken cancellationToken
    ) => peer.SendAsync(actor, HttpMethod.Post, "Events/subscriptions/Poll", Poll(), cancellationToken);

    private static Task<HttpResponseMessage> PatchNameAsync(
        ScimRegionalPeer peer,
        string resource,
        string name,
        CancellationToken cancellationToken
    )
    {
        var patch = new JsonObject
        {
            ["schemas"] = new JsonArray("urn:ietf:params:scim:api:messages:2.0:PatchOp"),
            ["Operations"] = new JsonArray(
                new JsonObject
                {
                    ["op"] = "replace",
                    ["path"] = "displayName",
                    ["value"] = name,
                }),
        };

        return peer.SendAsync("owner", HttpMethod.Patch, resource, patch, cancellationToken);
    }

    private static async Task RenameAsync(
        ScimRegionalPeer peer,
        string resource,
        string name,
        CancellationToken cancellationToken
    )
    {
        using var changed = await PatchNameAsync(peer, resource, name, cancellationToken);
        changed.EnsureSuccessStatusCode();
    }
}
