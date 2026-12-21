using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimMemberAgreementTests
{
    [Fact]
    public async Task Patch_OneOfTwoMembersOfAnAddress_KeepsTheOther()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartContactHostAsync(cancellationToken);
        var id = Id(
            await CreateContactAsync(host, ""","ExternalStreet":"Main 1","ExternalCity":"Linz" """, cancellationToken));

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

        Assert.Equal(("external", "Linz", "Main 2"), Address(address));
    }

    [Fact]
    public async Task Patch_RemoveOneOfTwoMembersOfAnAddress_KeepsTheAddress()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartContactHostAsync(cancellationToken);
        var id = Id(
            await CreateContactAsync(host, ""","ExternalStreet":"Main 1","ExternalCity":"Linz" """, cancellationToken));

        // Act
        var patched = await PatchContactAsync(
            host,
            id,
            """{"op":"remove","path":"ExternalStreet"}""",
            cancellationToken);

        // Assert
        var address = Assert.Single(
            patched
                .GetProperty("addresses")
                .EnumerateArray());

        Assert.Equal(("external", "Linz", (string?)null), Address(address));
    }

    [Fact]
    public async Task Patch_MemberOfAnExtensionElementTheContactLacks_CreatesTheExtensionAndChannel()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartContactHostAsync(cancellationToken);
        var id = Id(
            await host.ReadAsync(
                HttpMethod.Post,
                "/Contacts",
                HttpStatusCode.Created,
                cancellationToken,
                $$"""{"schemas":["{{UserSchema}}"],"userName":"ada"}"""));

        // Act
        var patched = await PatchContactAsync(
            host,
            id,
            """{"op":"add","path":"ExternalChannel","value":"ada-chat"}""",
            cancellationToken);

        // Assert
        Assert.Equal([("external", "ada-chat")], ContactChannels(patched));
    }

    [Fact]
    public async Task Patch_AgreedElementMarkTheClientSends_IsIgnored()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new AgreementAuthority(),
            new ScimProviderTestPolicy(),
            cancellationToken);

        var id = Id(await host.CreateUserAsync("ada", cancellationToken));

        // Act
        var (status, body) = await host.AnswerAsync(
            HttpMethod.Patch,
            "/Users/" + id,
            cancellationToken,
            $$"""
            {"schemas":["{{PatchSchema}}"],"Operations":[
            {"op":"replace","path":"emails.ExternalMail","value":"ada@partner.example"},
            {"op":"replace","path":"emails[type eq \"home\"].value","value":"ada@home.example",
            "urn:doka:scim:patch:agreedElement":true}]}
            """);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("noTarget", ScimType(body));
    }

    [Fact]
    public async Task Bulk_PatchElementMemberOnAUserWithoutIt_AddsTheTypedEmail()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new AgreementAuthority(),
            new ScimProviderTestPolicy(),
            cancellationToken);

        var id = Id(await host.CreateUserAsync("ada", cancellationToken));

        // Act
        var reply = await host.ReadAsync(
            HttpMethod.Post,
            "/Bulk",
            HttpStatusCode.OK,
            cancellationToken,
            $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
            {"method":"PATCH","path":"/Users/{{id}}","data":{"schemas":["{{PatchSchema}}"],"Operations":[
            {"op":"replace","path":"emails.ExternalMail","value":"ada@partner.example"}]} } ]}
            """);

        var read = await host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken);

        // Assert
        Assert.Equal(
            "200",
            reply
                .GetProperty("Operations")[0]
                .GetProperty("status")
                .GetString());

        Assert.Equal([("external", "ada@partner.example")], Emails(read));
    }

    [Fact]
    public async Task Patch_MemberOfAnElementWithTwoIdentifyingValues_CreatesTheElementWithBoth()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new AgreementAuthority(),
            new ScimProviderTestPolicy(),
            cancellationToken,
            new ScimMemberAgreement(
                ScimProviderTestPolicy.TenantId,
                ScimProviderTestPolicy.SourceId,
                "client",
                ScimIdentityResourceTypes.User,
                "mail-v2",
                new Dictionary<string, ScimMemberTarget>
                {
                    ["emails.ExternalMail"] = ScimMemberTarget.Element(
                        "emails",
                        new Dictionary<string, string>
                        {
                            ["type"] = "external",
                            ["display"] = "Partner",
                        }),
                }));

        var id = Id(await host.CreateUserAsync("ada", cancellationToken));

        // Act
        var patched = await host.ReadAsync(
            HttpMethod.Patch,
            "/Users/" + id,
            HttpStatusCode.OK,
            cancellationToken,
            $$"""
            {"schemas":["{{PatchSchema}}"],"Operations":[
            {"op":"replace","path":"emails.ExternalMail","value":"ada@partner.example"}]}
            """);

        // Assert
        var email = Assert.Single(
            patched
                .GetProperty("emails")
                .EnumerateArray());

        Assert.Equal(
            ("external", "Partner", "ada@partner.example"),
            (Text(email, "type"), Text(email, "display"), Text(email, "value")));
    }

    [Fact]
    public async Task Bulk_OperationWhoseMemberConflictsWithItsTarget_FailsAlone()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new AgreementAuthority(),
            new ScimProviderTestPolicy(),
            cancellationToken);

        // Act
        var reply = await host.ReadAsync(
            HttpMethod.Post,
            "/Bulk",
            HttpStatusCode.OK,
            cancellationToken,
            $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
            {"method":"POST","path":"/Users","bulkId":"ada","data":{"schemas":["{{UserSchema}}"],"userName":"ada",
            "emails":[{"value":"ada@other.example","type":"external"},
            {"value":"ada@work.example","type":"work","ExternalMail":"ada@partner.example"}]} },
            {"method":"POST","path":"/Users","bulkId":"bob","data":{"schemas":["{{UserSchema}}"],"userName":"bob"} } ]}
            """);

        // Assert
        var operations = reply.GetProperty("Operations");
        Assert.Equal(("400", "201"), (Text(operations[0], "status"), Text(operations[1], "status")));
    }

    [Fact]
    public async Task Post_MemberInABodyDeeperThanTheDefaultLimit_IsMappedUnderTheConfiguredDepth()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy
            {
                ConfigureServices = services =>
                {
                    services.AddSingleton(new ScimRequestBodyOptions { MaximumJsonDepth = 100 });
                    services.AddSingleton<IScimClientAgreementAuthority>(new AgreementAuthority());
                    services.AddSingleton(MailAgreement());
                },
            },
            cancellationToken);

        var deep = string.Concat(Enumerable.Repeat("""{"a":""", 80)) + "1" + new string('}', 80);

        // Act
        var created = await host.ReadAsync(
            HttpMethod.Post,
            "/Users",
            HttpStatusCode.Created,
            cancellationToken,
            $$"""
            {"schemas":["{{UserSchema}}"],"userName":"ada","Deep":{{deep}},
            "emails":[{"value":"ada@work.example","type":"work","ExternalMail":"ada@partner.example"}]}
            """);

        // Assert
        Assert.Equal([("work", "ada@work.example"), ("external", "ada@partner.example")], Emails(created));
    }

    [Fact]
    public async Task Bulk_MemberInDataDeeperThanTheDefaultLimit_IsMappedUnderTheConfiguredDepth()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy
            {
                ConfigureServices = services =>
                {
                    services.AddSingleton(new ScimRequestBodyOptions { MaximumJsonDepth = 100 });
                    services.AddSingleton<IScimClientAgreementAuthority>(new AgreementAuthority());
                    services.AddSingleton(MailAgreement());
                },
            },
            cancellationToken);

        var deep = string.Concat(Enumerable.Repeat("""{"a":""", 80)) + "1" + new string('}', 80);

        // Act
        var reply = await host.ReadAsync(
            HttpMethod.Post,
            "/Bulk",
            HttpStatusCode.OK,
            cancellationToken,
            $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
            {"method":"POST","path":"/Users","bulkId":"ada","data":{"schemas":["{{UserSchema}}"],"userName":"ada",
            "Deep":{{deep}},"emails":[{"value":"ada@work.example","type":"work","ExternalMail":"ada@x.example"}]} } ]}
            """);

        // Assert
        Assert.Equal(
            "201",
            Text(
                reply
                    .GetProperty("Operations")[0],
                "status"));
    }

    [Fact]
    public async Task Bulk_ClientMarkInAnUnmappedOperationBesideAMappedOne_IsIgnored()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new AgreementAuthority(),
            new ScimProviderTestPolicy(),
            cancellationToken);

        var ada = Id(await host.CreateUserAsync("ada", cancellationToken));
        var bob = Id(await host.CreateUserAsync("bob", cancellationToken));

        // Act
        var reply = await host.ReadAsync(
            HttpMethod.Post,
            "/Bulk",
            HttpStatusCode.OK,
            cancellationToken,
            $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
            {"method":"PATCH","path":"/Users/{{ada}}","data":{"schemas":["{{PatchSchema}}"],"Operations":[
            {"op":"replace","path":"emails[type eq \"home\"].value","value":"ada@home.example",
            "urn:doka:scim:patch:agreedElement":true}]} },
            {"method":"PATCH","path":"/Users/{{bob}}","data":{"schemas":["{{PatchSchema}}"],"Operations":[
            {"op":"replace","path":"emails.ExternalMail","value":"bob@partner.example"}]} } ]}
            """);

        // Assert
        var operations = reply.GetProperty("Operations");
        Assert.Equal(("400", "200"), (Text(operations[0], "status"), Text(operations[1], "status")));
    }
}
