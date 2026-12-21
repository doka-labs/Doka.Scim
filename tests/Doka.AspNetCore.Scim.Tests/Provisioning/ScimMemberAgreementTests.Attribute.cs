using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimMemberAgreementTests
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
    public async Task Post_RootMember_SetsTheExtensionAttribute()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartPartnerHostAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        var created = await CreatePartnerAsync(host, cancellationToken);

        // Assert
        Assert.Equal(
            "ada@partner.example",
            created
                .GetProperty(Contact)
                .GetProperty("externalEmail")
                .GetString());

        Assert.Contains(
            Contact,
            created
                .GetProperty("schemas")
                .EnumerateArray()
                .Select(schema => schema.GetString()));
    }

    [Fact]
    public async Task Patch_RootMember_ReplacesTheExtensionAttribute()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartPartnerHostAsync(new ScimProviderTestPolicy(), cancellationToken);
        var id = Id(await CreatePartnerAsync(host, cancellationToken));

        // Act
        var patched = await host.ReadAsync(
            HttpMethod.Patch,
            "/Partners/" + id,
            HttpStatusCode.OK,
            cancellationToken,
            $$"""
            {"schemas":["{{PatchSchema}}"],"Operations":[
            {"op":"replace","path":"ExternalMail","value":"ada@other.example"}]}
            """);

        // Assert
        Assert.Equal(
            "ada@other.example",
            patched
                .GetProperty(Contact)
                .GetProperty("externalEmail")
                .GetString());
    }

    [Fact]
    public async Task Search_FilterAndSortOnTheRootMember_UseTheExtensionAttribute()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartPartnerHostAsync(new ScimProviderTestPolicy(), cancellationToken);
        await CreatePartnerAsync(host, cancellationToken);

        // Act
        var found = await host.ReadAsync(
            HttpMethod.Get,
            "/Partners?sortBy=ExternalMail&attributes=ExternalMail&filter="
            + Uri.EscapeDataString("ExternalMail eq \"ada@partner.example\""),
            HttpStatusCode.OK,
            cancellationToken);

        // Assert
        var partner = found
            .GetProperty("Resources")[0];

        Assert.Equal(
            "ada@partner.example",
            partner
                .GetProperty(Contact)
                .GetProperty("externalEmail")
                .GetString());

        Assert.False(partner.TryGetProperty("userName", out _));
    }

    [Fact]
    public async Task Post_RootMemberAgainstADifferentTarget_IsRejected()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartPartnerHostAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        var (status, body) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Partners",
            cancellationToken,
            $$$"""
            {"schemas":["{{{UserSchema}}}","{{{Contact}}}"],"userName":"ada","ExternalMail":"ada@partner.example",
            "{{{Contact}}}":{"externalEmail":"ada@other.example"}}
            """);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("invalidValue", ScimType(body));
    }

    [Fact]
    public void Create_MemberTheSchemaDefines_IsRefused()
    {
        // Act
        var error = Record.Exception(() => Agreement(
            ScimIdentityResourceTypes.User,
            "emails.display",
            ScimMemberTarget.AttributePath("displayName")));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [InlineData("id")]
    [InlineData("meta.created")]
    [InlineData("emails")]
    [InlineData("unknownAttribute")]
    public void Create_AttributeTargetThatCannotReceiveTheValue_IsRefused(
        string target
    )
    {
        // Act
        var error = Record.Exception(() => Agreement(
            ScimIdentityResourceTypes.User,
            "ExternalMail",
            ScimMemberTarget.AttributePath(target)));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [InlineData("emails", "value")]
    [InlineData("emails", "unknown")]
    [InlineData("userName", "type")]
    [InlineData("unknownAttribute", "type")]
    public void Create_ElementTargetThatCannotReceiveTheValue_IsRefused(
        string attribute,
        string fixedName
    )
    {
        // Act
        var error = Record.Exception(() => Agreement(
            ScimIdentityResourceTypes.User,
            "ExternalMail",
            ScimMemberTarget.Element(attribute, new Dictionary<string, string> { [fixedName] = "external" })));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void Create_ValidElementTarget_DescribesItsMember()
    {
        // Act
        var agreement = MailAgreement();

        // Assert
        Assert.Equal(["emails.ExternalMail"], agreement.Members.Keys);
    }

    private static ScimMemberAgreement Agreement(
        ScimResourceTypeDefinition type,
        string member,
        ScimMemberTarget target
    ) => new(
        ScimProviderTestPolicy.TenantId,
        ScimProviderTestPolicy.SourceId,
        "client",
        type,
        "v1",
        new Dictionary<string, ScimMemberTarget> { [member] = target });

    private static Task<ScimProviderTestHost> StartPartnerHostAsync(
        ScimProviderTestPolicy policy,
        CancellationToken cancellationToken
    )
    {
        var mounted = new ScimProviderTestPolicy
        {
            MountedTypes = [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group, s_partner],
            Log = policy.Log,
            RejectUnknownMembers = policy.RejectUnknownMembers,
            ChannelGrant = policy.ChannelGrant,
        };

        mounted.ProvisionedTypes.Add(s_partner.Name);

        return StartAsync(
            new AgreementAuthority(),
            mounted,
            cancellationToken,
            Agreement(s_partner, "ExternalMail", ScimMemberTarget.AttributePath(Contact + ":externalEmail")));
    }

    private static Task<JsonElement> CreatePartnerAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    ) => host.ReadAsync(
        HttpMethod.Post,
        "/Partners",
        HttpStatusCode.Created,
        cancellationToken,
        $$"""
        {"schemas":["{{UserSchema}}"],"userName":"ada","ExternalMail":"ada@partner.example"}
        """);

    /// <summary>Gets whether a channel field path names the externalEmail attribute of the contact extension.</summary>
    private static bool IsExternalEmail(
        string path
    ) => path.EndsWith(":externalEmail", StringComparison.OrdinalIgnoreCase);
}
