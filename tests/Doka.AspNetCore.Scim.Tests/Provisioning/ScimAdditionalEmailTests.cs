using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

/// <summary>
///     The two conforming ways a client sends an additional email address: another element of <c>emails</c> with a
///     type of its own, or an attribute of an extension schema the host defines.
/// </summary>
public sealed class ScimAdditionalEmailTests
{
    private const string Contact = "urn:example:scim:schemas:extension:contact:1.0:User";

    private static readonly ScimResourceTypeDefinition s_partner = new(
        "Partner",
        "/Partners",
        ScimIdentitySchemas.User,
        [
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    Contact,
                    "Contact",
                    [new ScimAttributeDefinition("externalEmail", ScimAttributeType.Text)]),
                false),
        ]);

    [Fact]
    public async Task Filter_EmailOfAnAdditionalType_FindsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        await CreateWithExternalEmailAsync(host, cancellationToken);

        // Act
        // WHY: The provider takes a filter on an email address only in the body of a search, never in a URL.
        var found = await host.ReadAsync(
            HttpMethod.Post,
            "/Users/.search",
            HttpStatusCode.OK,
            cancellationToken,
            """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:SearchRequest"],
            "filter":"emails[type eq \"external\" and value eq \"ada@partner.example\"]"}
            """);

        // Assert
        Assert.Equal(
            1,
            found
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Fact]
    public async Task Patch_EmailOfAnAdditionalType_ReplacesOnlyThatEmail()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var id = await CreateWithExternalEmailAsync(host, cancellationToken);

        // Act
        var patched = await host.ReadAsync(
            HttpMethod.Patch,
            "/Users/" + id,
            HttpStatusCode.OK,
            cancellationToken,
            """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
            {"op":"replace","path":"emails[type eq \"external\"].value","value":"ada@other.example"}]}
            """);

        // Assert
        Assert.Equal(
            [("work", "ada@work.example"), ("external", "ada@other.example")],
            patched
                .GetProperty("emails")
                .EnumerateArray()
                .Select(email => (email
                    .GetProperty("type")
                    .GetString(), email
                    .GetProperty("value")
                    .GetString()))
                .ToArray());
    }

    [Fact]
    public async Task Filter_ExtensionAttribute_FindsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartPartnerHostAsync(cancellationToken);
        await CreatePartnerAsync(host, cancellationToken);

        // Act
        var found = await host.ReadAsync(
            HttpMethod.Get,
            "/Partners?filter=" + Uri.EscapeDataString(Contact + ":externalEmail eq \"ada@partner.example\""),
            HttpStatusCode.OK,
            cancellationToken);

        // Assert
        Assert.Equal(
            1,
            found
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Fact]
    public async Task Patch_ExtensionAttribute_ReplacesItsValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartPartnerHostAsync(cancellationToken);
        var id = await CreatePartnerAsync(host, cancellationToken);

        // Act
        var patched = await host.ReadAsync(
            HttpMethod.Patch,
            "/Partners/" + id,
            HttpStatusCode.OK,
            cancellationToken,
            $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
            {"op":"replace","path":"{{Contact}}:externalEmail","value":"ada@other.example"}]}
            """);

        // Assert
        Assert.Equal(
            "ada@other.example",
            patched
                .GetProperty(Contact)
                .GetProperty("externalEmail")
                .GetString());
    }

    private static async Task<string> CreateWithExternalEmailAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    )
    {
        var created = await host.CreateUserAsync(
            "ada",
            cancellationToken,
            """
            ,"emails":[{"value":"ada@work.example","type":"work"},
            {"value":"ada@partner.example","type":"external"}]
            """);

        return created
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The created user has no id.");
    }

    private static async Task<ScimProviderTestHost> StartPartnerHostAsync(
        CancellationToken cancellationToken
    )
    {
        var policy = new ScimProviderTestPolicy
        {
            MountedTypes = [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group, s_partner],
        };

        policy.ProvisionedTypes.Add(s_partner.Name);

        return await ScimProviderTestHost.StartAsync(policy, cancellationToken);
    }

    private static async Task<string> CreatePartnerAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    )
    {
        var created = await host.ReadAsync(
            HttpMethod.Post,
            "/Partners",
            HttpStatusCode.Created,
            cancellationToken,
            $$$"""
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User","{{{Contact}}}"],"userName":"ada",
            "{{{Contact}}}":{"externalEmail":"ada@partner.example"}}
            """);

        return created
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The created partner has no id.");
    }
}
