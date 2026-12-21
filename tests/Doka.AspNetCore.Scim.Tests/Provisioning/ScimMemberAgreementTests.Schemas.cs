using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimMemberAgreementTests
{
    private const string Channels = "urn:example:scim:schemas:extension:channels:1.0:User";

    private static readonly ScimResourceTypeDefinition s_contact = new(
        "Contact",
        "/Contacts",
        ScimIdentitySchemas.User,
        [
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    Channels,
                    "Channels",
                    [
                        new ScimAttributeDefinition("costCenter", ScimAttributeType.Text),
                        new ScimAttributeDefinition(
                            "channels",
                            ScimAttributeType.Complex,
                            true,
                            subAttributes:
                            [
                                new ScimAttributeDefinition("value", ScimAttributeType.Text),
                                new ScimAttributeDefinition("type", ScimAttributeType.Text),
                                new ScimAttributeDefinition(
                                    "issued",
                                    ScimAttributeType.Text,
                                    mutability: ScimMutability.ReadOnly),
                            ]),
                        new ScimAttributeDefinition(
                            "office",
                            ScimAttributeType.Complex,
                            subAttributes: [new ScimAttributeDefinition("building", ScimAttributeType.Text)]),
                    ]),
                false),
        ]);

    [Fact]
    public async Task Post_MemberWithAReceivingSubAttribute_CompletesTheAgreedAddress()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartContactHostAsync(cancellationToken);

        // Act
        var created = await CreateContactAsync(
            host,
            ""","ExternalStreet":"Main 1","addresses":[{"type":"external","locality":"Linz"}]""",
            cancellationToken);

        // Assert
        var address = Assert.Single(
            created
                .GetProperty("addresses")
                .EnumerateArray());

        Assert.Equal(("external", "Linz", "Main 1"), Address(address));
    }

    [Fact]
    public async Task Patch_MemberWithAReceivingSubAttribute_ReplacesTheAgreedAddress()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartContactHostAsync(cancellationToken);
        var id = Id(await CreateContactAsync(host, ""","ExternalStreet":"Main 1" """, cancellationToken));

        // Act
        var patched = await PatchContactAsync(
            host,
            id,
            """{"op":"replace","path":"ExternalStreet","value":"Main 2"}""",
            cancellationToken);

        // Assert
        var address = Assert.Single(
            patched
                .GetProperty("addresses")
                .EnumerateArray());

        Assert.Equal(("external", (string?)null, "Main 2"), Address(address));
    }

    [Theory]
    [InlineData("ExternalStreet eq \"Main 1\"")]
    [InlineData("urn:example:scim:schemas:extension:channels:1.0:User:legacyCode eq \"C1\"")]
    [InlineData("ExternalChannel eq \"ada-chat\"")]
    public async Task Search_FilterOnAMemberOfAnotherSchemaOrSubAttribute_FindsTheContact(
        string filter
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartContactHostAsync(cancellationToken);
        await CreateContactAsync(
            host,
            $$$"""
            ,"ExternalStreet":"Main 1","ExternalChannel":"ada-chat","{{{Channels}}}":{"legacyCode":"C1"}
            """,
            cancellationToken);

        // Act
        var found = await host.ReadAsync(
            HttpMethod.Post,
            "/Contacts/.search",
            HttpStatusCode.OK,
            cancellationToken,
            $$"""{"schemas":["{{SearchSchema}}"],"filter":{{JsonSerializer.Serialize(filter)}} }""");

        // Assert
        Assert.Equal(
            1,
            found
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Fact]
    public async Task Search_UnqualifiedNameOfAnExtensionMember_IsNoAgreedMember()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartContactHostAsync(cancellationToken);

        // Act
        var (status, body) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Contacts?filter=" + Uri.EscapeDataString("legacyCode eq \"C1\""),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("invalidFilter", ScimType(body));
    }

    [Fact]
    public async Task Post_MemberOfAnExtensionElement_AddsTheAgreedChannel()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartContactHostAsync(cancellationToken);

        // Act
        var created = await CreateContactAsync(host, ""","ExternalChannel":"ada-chat" """, cancellationToken);

        // Assert
        Assert.Equal([("external", "ada-chat")], ContactChannels(created));
    }

    [Fact]
    public async Task Patch_MemberOfAnExtensionElement_ReplacesTheAgreedChannel()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartContactHostAsync(cancellationToken);
        var id = Id(await CreateContactAsync(host, ""","ExternalChannel":"ada-chat" """, cancellationToken));

        // Act
        var patched = await PatchContactAsync(
            host,
            id,
            """{"op":"replace","path":"ExternalChannel","value":"ada-call"}""",
            cancellationToken);

        // Assert
        Assert.Equal([("external", "ada-call")], ContactChannels(patched));
    }

    [Theory]
    [InlineData(
        """
        ,"urn:example:scim:schemas:extension:channels:1.0:User":{"legacyCode":"C1"}
        """)]
    [InlineData(
        """
        ,"urn:example:scim:schemas:extension:channels:1.0:User:legacyCode":"C1"
        """)]
    public async Task Post_MemberOfAnExtensionObject_SetsItsTarget(
        string member
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartContactHostAsync(cancellationToken);

        // Act
        var created = await CreateContactAsync(host, member, cancellationToken);

        // Assert
        Assert.Equal("C1", CostCenter(created));
    }

    [Theory]
    [InlineData(
        """
        {"op":"replace","path":"urn:example:scim:schemas:extension:channels:1.0:User:legacyCode","value":"C2"}
        """)]
    [InlineData(
        """
        {"op":"replace","value":{"urn:example:scim:schemas:extension:channels:1.0:User:legacyCode":"C2"}}
        """)]
    [InlineData(
        """
        {"op":"replace","value":{"urn:example:scim:schemas:extension:channels:1.0:User":{"legacyCode":"C2"}}}
        """)]
    public async Task Patch_MemberOfAnExtensionObject_ReplacesItsTargetAndKeepsTheExtension(
        string operation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartContactHostAsync(cancellationToken);
        var id = Id(await CreateContactAsync(host, ""","ExternalChannel":"ada-chat" """, cancellationToken));

        // Act
        var patched = await PatchContactAsync(host, id, operation, cancellationToken);

        // Assert
        Assert.Equal("C2", CostCenter(patched));
        Assert.Equal([("external", "ada-chat")], ContactChannels(patched));
    }

    [Fact]
    public async Task Patch_ReplaceWithoutPathCarryingADifferentAgreedChannel_IsRejected()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartContactHostAsync(cancellationToken);
        var id = Id(await CreateContactAsync(host, ""","ExternalChannel":"ada-chat" """, cancellationToken));

        // Act
        var (status, body) = await host.AnswerAsync(
            HttpMethod.Patch,
            "/Contacts/" + id,
            cancellationToken,
            $$$"""
            {"schemas":["{{{PatchSchema}}}"],"Operations":[{"op":"replace","value":{"ExternalChannel":"ada-call",
            "{{{Channels}}}":{"channels":[{"type":"external","value":"ada-other"}] } } }]}
            """);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("invalidValue", ScimType(body));
    }

    [Fact]
    public async Task Post_MemberInsideAComplexAttributeOfAnExtension_SetsItsTarget()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartContactHostAsync(cancellationToken);

        // Act
        var created = await CreateContactAsync(
            host,
            $$$"""
            ,"{{{Channels}}}":{"office":{"building":"B","legacyRoom":"4.12"}}
            """,
            cancellationToken);

        // Assert
        Assert.Equal(
            "4.12",
            created
                .GetProperty("title")
                .GetString());
    }

    [Theory]
    [InlineData(Channels + ":costCenter")]
    [InlineData(Channels + ":office.building")]
    [InlineData("urn:example:scim:schemas:extension:unknown:1.0:User:legacyCode")]
    [InlineData(Channels + ":legacyCode.part")]
    public void Create_MemberOfAnExtensionThatCannotBeAgreed_IsRefused(
        string member
    )
    {
        // Act
        var error = Record.Exception(() => Agreement(s_contact, member, ScimMemberTarget.AttributePath("title")));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [InlineData(Channels + ":channels", "unknown")]
    [InlineData(Channels + ":channels", "issued")]
    [InlineData(Channels + ":channels", "type")]
    [InlineData(Channels + ":office", "building")]
    [InlineData("urn:example:scim:schemas:extension:unknown:1.0:User:channels", "value")]
    public void Create_ElementTargetWithoutAWritableReceivingSubAttribute_IsRefused(
        string attribute,
        string receiver
    )
    {
        // Act
        var error = Record.Exception(() => Agreement(
            s_contact,
            "ExternalChannel",
            ScimMemberTarget.Element(attribute, new Dictionary<string, string> { ["type"] = "external" }, receiver)));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void Create_SameNameAtTheRootAndInAnExtension_AreTwoMembers()
    {
        // Act
        var agreement = new ScimMemberAgreement(
            ScimProviderTestPolicy.TenantId,
            ScimProviderTestPolicy.SourceId,
            "client",
            s_contact,
            "v1",
            new Dictionary<string, ScimMemberTarget>
            {
                ["legacyCode"] = ScimMemberTarget.AttributePath("title"),
                [Channels + ":legacyCode"] = ScimMemberTarget.AttributePath(Channels + ":costCenter"),
            });

        // Assert
        Assert.Equal(2, agreement.Members.Count);
    }

    private static Task<ScimProviderTestHost> StartContactHostAsync(
        CancellationToken cancellationToken
    )
    {
        var mounted = new ScimProviderTestPolicy
        {
            MountedTypes = [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group, s_contact],
        };

        mounted.ProvisionedTypes.Add(s_contact.Name);

        return StartAsync(
            new AgreementAuthority(),
            mounted,
            cancellationToken,
            new ScimMemberAgreement(
                ScimProviderTestPolicy.TenantId,
                ScimProviderTestPolicy.SourceId,
                "client",
                s_contact,
                "v1",
                new Dictionary<string, ScimMemberTarget>
                {
                    ["ExternalStreet"] =
                        ScimMemberTarget.Element(
                            "addresses",
                            new Dictionary<string, string> { ["type"] = "external" },
                            "streetAddress"),
                    ["ExternalCity"] =
                        ScimMemberTarget.Element(
                            "addresses",
                            new Dictionary<string, string> { ["type"] = "external" },
                            "locality"),
                    ["ExternalChannel"] = ScimMemberTarget.Element(
                        Channels + ":channels",
                        new Dictionary<string, string> { ["type"] = "external" }),
                    [Channels + ":legacyCode"] = ScimMemberTarget.AttributePath(Channels + ":costCenter"),
                    [Channels + ":office.legacyRoom"] = ScimMemberTarget.AttributePath("title"),
                }));
    }

    private static Task<JsonElement> CreateContactAsync(
        ScimProviderTestHost host,
        string members,
        CancellationToken cancellationToken
    ) => host.ReadAsync(
        HttpMethod.Post,
        "/Contacts",
        HttpStatusCode.Created,
        cancellationToken,
        $$"""
        {"schemas":["{{UserSchema}}","{{Channels}}"],"userName":"ada"{{members.Trim()}} }
        """);

    private static Task<JsonElement> PatchContactAsync(
        ScimProviderTestHost host,
        string id,
        string operation,
        CancellationToken cancellationToken
    ) => host.ReadAsync(
        HttpMethod.Patch,
        "/Contacts/" + id,
        HttpStatusCode.OK,
        cancellationToken,
        $$"""
        {"schemas":["{{PatchSchema}}"],"Operations":[{{operation.Trim()}}]}
        """);

    private static (string? Type, string? Locality, string? Street) Address(
        JsonElement address
    ) => (Text(address, "type"), Text(address, "locality"), Text(address, "streetAddress"));

    private static (string? Type, string? Value)[] ContactChannels(
        JsonElement contact
    ) => contact.TryGetProperty(Channels, out var extension) && extension.TryGetProperty("channels", out var channels)
        ? channels
            .EnumerateArray()
            .Select(channel => (Text(channel, "type"), Text(channel, "value")))
            .ToArray()
        : [];

    private static string? CostCenter(
        JsonElement contact
    ) => contact.TryGetProperty(Channels, out var extension)
        ? Text(extension, "costCenter")
        : null;

    private static string? Text(
        JsonElement owner,
        string name
    ) => owner.TryGetProperty(name, out var value)
        ? value.GetString()
        : null;
}
