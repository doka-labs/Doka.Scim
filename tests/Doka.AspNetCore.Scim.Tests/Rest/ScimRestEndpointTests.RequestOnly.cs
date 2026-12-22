using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Rest;

public sealed partial class ScimRestEndpointTests
{
    private const string BadgeSchema = "urn:example:params:scim:schemas:extension:badge:2.0:User";

    /// <summary>A User type whose extension holds an attribute and a sub-attribute returned only on request.</summary>
    private static readonly ScimResourceTypeDefinition s_badgeUser = new(
        "User",
        "/Users",
        ScimIdentitySchemas.User,
        [
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    BadgeSchema,
                    "Badge",
                    [
                        new ScimAttributeDefinition("badge", ScimAttributeType.Text, returned: ScimReturned.Request),
                        new ScimAttributeDefinition(
                            "card",
                            ScimAttributeType.Complex,
                            subAttributes:
                            [
                                new ScimAttributeDefinition(
                                    "pin",
                                    ScimAttributeType.Text,
                                    returned: ScimReturned.Request),
                                new ScimAttributeDefinition("color", ScimAttributeType.Text),
                            ]),
                    ]),
                false),
        ]);

    private static ScimRestChannelOptions BadgeChannel => new(
        "hr",
        new ScimRestResource(
            new ScimImportMap(
                s_badgeUser,
                [
                    new ScimImportField(["number"], new ScimFilterPath(null, "externalId", null)),
                    new ScimImportField(["login"], new ScimFilterPath(null, "userName", null)),
                ]),
            ["number"],
            new ScimFilterPath(null, "externalId", null)),
        null);

    [Fact]
    public async Task Put_AttributesReturnedOnlyOnRequest_KeepTheirValues()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { MountedTypes = [s_badgeUser, ScimIdentityResourceTypes.Group] };
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy, BadgeChannel);
        var id = await CreateBadgeUserAsync(host, cancellationToken);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Put,
            "/users/P-1",
            cancellationToken,
            """{"number":"P-1","login":"alicia"}""");

        // Assert
        Assert.True(answer.Status == HttpStatusCode.OK, answer.Text);
        var badge = await ReadBadgeAsync(host, id, cancellationToken);
        Assert.Equal(
            ("B-1", "1234", "red"),
            (Text(badge, "badge"), Text(badge.GetProperty("card"), "pin"), Text(badge.GetProperty("card"), "color")));
    }

    [Fact]
    public async Task Put_WhileAnAttributeReturnedOnlyOnRequestChanges_Returns409AndKeepsTheChange()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { MountedTypes = [s_badgeUser, ScimIdentityResourceTypes.Group] };
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy, BadgeChannel);
        var id = await CreateBadgeUserAsync(host, cancellationToken);
        var scim = host.Scim;
        var replacements = 0;
        policy.BeforeResolve = (operation, token) => operation == ScimProvisioningOperation.Replace
            && Interlocked.Increment(ref replacements) == 2
                ? scim.ReadAsync(
                    HttpMethod.Patch,
                    "/Users/" + id,
                    HttpStatusCode.OK,
                    token,
                    $$"""
                    {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
                    "Operations":[{"op":"replace","path":"{{BadgeSchema}}:badge","value":"B-2"}]}
                    """)
                : Task.CompletedTask;

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Put,
            "/users/P-1",
            cancellationToken,
            """{"number":"P-1","login":"alicia"}""");

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, answer.Status);
        var badge = await ReadBadgeAsync(host, id, cancellationToken);
        Assert.Equal("B-2", Text(badge, "badge"));
    }

    private static async Task<string> CreateBadgeUserAsync(
        ScimRestTestHost host,
        CancellationToken cancellationToken
    )
    {
        var user = await host.Scim.ReadAsync(
            HttpMethod.Post,
            "/Users",
            HttpStatusCode.Created,
            cancellationToken,
            """
                {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User","BADGE"],
                "userName":"alice","externalId":"P-1",
                "BADGE":{"badge":"B-1","card":{"pin":"1234","color":"red"}}}
                """.Replace("BADGE", BadgeSchema, StringComparison.Ordinal));

        return user
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The user has no id.");
    }

    private static async Task<JsonElement> ReadBadgeAsync(
        ScimRestTestHost host,
        string id,
        CancellationToken cancellationToken
    )
    {
        var user = await host.ReadScimAsync(
            "/Users/" + id + "?attributes=" + Uri.EscapeDataString(BadgeSchema + ":badge," + BadgeSchema + ":card"),
            cancellationToken);

        return user.GetProperty(BadgeSchema);
    }
}
