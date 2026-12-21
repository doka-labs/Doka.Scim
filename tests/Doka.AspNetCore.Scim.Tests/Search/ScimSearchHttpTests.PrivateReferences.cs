using System.Text.Json.Nodes;
using Doka.AspNetCore.Scim.Credentials;
using Doka.Scim.Protocol.Credentials;

namespace Doka.AspNetCore.Scim.Tests.Search;

/// <summary>
/// Cases on replaying immutable, never returned references through the collections they are mounted at.
/// </summary>
public sealed partial class ScimSearchHttpTests
{
    [Fact]
    public async Task PostAsset_ImmutableNeverReturnedOwners_OmitsThemFromTheResponse()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartOwnedAssetsAsync(cancellationToken);

        // Act
        using var created = await host.SendAsync("Assets", "all", AssetWithOwner("Staff/A"), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.False((await BodyAsync(created, cancellationToken)).ContainsKey("owners"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PutOrPatch_SameImmutableOwnerThroughAnotherMountOfItsCollection_IsAccepted(
        bool patch
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartOwnedAssetsAsync(cancellationToken);
        var asset = await host.CreateOwnedAssetAsync(cancellationToken);

        // Act
        using var repeated = await host.ReplayOwnerAsync(asset.Id, "v2/Staff/A", patch, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
    }

    [Theory]
    [InlineData(false, "v2/Staff/B")]
    [InlineData(true, "v2/Staff/B")]
    [InlineData(false, "v3/Staff/A")]
    [InlineData(true, "v3/Staff/A")]
    public async Task PutOrPatch_AnotherImmutableOwner_IsRejectedForMutability(
        bool patch,
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartOwnedAssetsAsync(cancellationToken);
        var asset = await host.CreateOwnedAssetAsync(cancellationToken);

        // Act
        using var different = await host.ReplayOwnerAsync(asset.Id, target, patch, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, different.StatusCode);
        Assert.Equal("mutability", (string?)(await BodyAsync(different, cancellationToken))["scimType"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PutOrPatch_ReplaysOfImmutableOwners_LeaveTheResourceAndTheJournalUnchanged(
        bool patch
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartOwnedAssetsAsync(cancellationToken);
        var asset = await host.CreateOwnedAssetAsync(cancellationToken);
        var history = await host.ReadChangedAttributesAsync(asset.Id, cancellationToken);

        // Act
        // WHY: The accepted and both rejected replays together must leave no trace, so they form one act.
        foreach (var target in new[] { "v2/Staff/A", "v2/Staff/B", "v3/Staff/A" })
        {
            using var replay = await host.ReplayOwnerAsync(asset.Id, target, patch, cancellationToken);
        }

        // Assert
        Assert.Single(history);
        var current = await host.PageAsync("Assets/" + asset.Id, "all", cancellationToken);
        Assert.True(JsonNode.DeepEquals(asset.Original, current));
        Assert.Equal(history, await host.ReadChangedAttributesAsync(asset.Id, cancellationToken));
    }

    private static JsonArray Owners(
        string reference
    ) => new(new JsonObject { ["$ref"] = reference });

    private static JsonObject AssetWithOwner(
        string reference
    ) => new()
    {
        ["schemas"] = new JsonArray("urn:example:asset"),
        ["owners"] = Owners(reference),
    };

    /// <summary>
    /// Starts a host with users at Staff, rosters at v3/Staff and assets whose owners are immutable, never returned
    /// references to either.
    /// </summary>
    private static async Task<ScimSearchHttpTests> StartOwnedAssetsAsync(
        CancellationToken cancellationToken
    )
    {
        var staff = new ScimResourceTypeDefinition("User", "/Staff", ScimIdentitySchemas.User);
        var roster = new ScimResourceTypeDefinition("Roster", "/v3/Staff", ScimIdentitySchemas.User);
        var asset = new ScimResourceTypeDefinition(
            "Asset",
            "/Assets",
            new ScimSchemaDefinition(
                "urn:example:asset",
                "Asset",
                [
                    new ScimAttributeDefinition(
                        "owners",
                        ScimAttributeType.Complex,
                        multiValued: true,
                        mutability: ScimMutability.Immutable,
                        returned: ScimReturned.Never,
                        subAttributes:
                        [
                            new ScimAttributeDefinition(
                                "$ref",
                                ScimAttributeType.Reference,
                                referenceTypes: ["User", "Roster"]),
                        ]),
                ]));

        var host = new ScimSearchHttpTests();
        await host.StartAsync(
            new SearchHostOptions
            {
                ResourceTypes = [staff, roster, asset],
                ConfigureServices = services
                    => services.AddSingleton<IScimCustomAttributeProtection, ScimCustomAttributeProtection>(),
            },
            cancellationToken);

        return host;
    }

    private async Task<OwnedAsset> CreateOwnedAssetAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync("Assets", "all", AssetWithOwner("Staff/A"), cancellationToken);
        created.EnsureSuccessStatusCode();
        var original = await BodyAsync(created, cancellationToken);
        var id = (string?)original["id"] ?? throw new InvalidOperationException("The asset has no id.");

        return new OwnedAsset(id, original);
    }

    /// <summary>Replays the owners with a PUT of the whole asset or with a PATCH that replaces them.</summary>
    private Task<HttpResponseMessage> ReplayOwnerAsync(
        string id,
        string reference,
        bool patch,
        CancellationToken cancellationToken
    ) => patch
        ? SendAsync(
            "Assets/" + id,
            "all",
            new JsonObject
            {
                ["schemas"] = new JsonArray("urn:ietf:params:scim:api:messages:2.0:PatchOp"),
                ["Operations"] = new JsonArray(
                    new JsonObject
                    {
                        ["op"] = "replace",
                        ["path"] = "owners",
                        ["value"] = Owners(reference),
                    }),
            },
            HttpMethod.Patch,
            cancellationToken)
        : SendAsync("Assets/" + id, "all", AssetWithOwner(reference), HttpMethod.Put, cancellationToken);

    /// <summary>The id of a created asset and the representation the creation returned.</summary>
    private sealed record OwnedAsset(
        string Id,
        JsonObject Original
    );
}
