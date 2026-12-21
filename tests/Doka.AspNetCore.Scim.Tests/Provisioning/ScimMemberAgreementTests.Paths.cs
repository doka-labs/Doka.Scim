using System.Globalization;
using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimMemberAgreementTests
{
    private const string Enterprise = "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User";

    [Fact]
    public async Task Search_RootMemberWithoutTheTargetReadGrant_AnswersLikeTheTargetFilter()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            ChannelGrant = type => ScimTestChannels.Except(type, IsExternalEmail, _ => false),
        };

        await using var host = await StartPartnerHostAsync(policy, cancellationToken);
        await CreatePartnerAsync(host, cancellationToken);

        // Act
        var (direct, directBody) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Partners/.search",
            cancellationToken,
            $$"""{"schemas":["{{SearchSchema}}"],"filter":"{{Contact}}:externalEmail eq \"ada@partner.example\""}""");

        var (aliased, aliasedBody) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Partners/.search",
            cancellationToken,
            $$"""{"schemas":["{{SearchSchema}}"],"filter":"ExternalMail eq \"ada@partner.example\""}""");

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, direct);
        Assert.Equal(direct, aliased);
        Assert.Equal(Outcome(directBody), Outcome(aliasedBody));
    }

    [Fact]
    public async Task Patch_PathWithAClosingBracketOnly_IsRejectedAsAnInvalidPath()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new AgreementAuthority(),
            new ScimProviderTestPolicy(),
            cancellationToken);

        var id = await CreateWithExternalAsync(host, cancellationToken);

        // Act
        var (status, body) = await host.AnswerAsync(
            HttpMethod.Patch,
            "/Users/" + id,
            cancellationToken,
            $$"""
            {"schemas":["{{PatchSchema}}"],"Operations":[
            {"op":"replace","path":"emails]ExternalMail","value":"ada@other.example"}]}
            """);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("invalidPath", ScimType(body));
    }

    [Fact]
    public async Task Patch_PathlessReplaceOfARootElementMember_KeepsTheOtherEmails()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new AgreementAuthority(),
            new ScimProviderTestPolicy(),
            cancellationToken,
            RootMailAgreement());

        var id = Id(
            await host.CreateUserAsync(
                "ada",
                cancellationToken,
                ""","emails":[{"value":"ada@work.example","type":"work"}]"""));

        // Act
        var patched = await host.ReadAsync(
            HttpMethod.Patch,
            "/Users/" + id,
            HttpStatusCode.OK,
            cancellationToken,
            $$"""
            {"schemas":["{{PatchSchema}}"],"Operations":[
            {"op":"replace","value":{"ExternalMail":"ada@partner.example"} } ]}
            """);

        // Assert
        Assert.Equal([("work", "ada@work.example"), ("external", "ada@partner.example")], Emails(patched));
    }

    [Fact]
    public async Task Patch_AddOfAnElementCarryingOnlyTheMember_AddsOnlyTheTypedEmail()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new AgreementAuthority(),
            new ScimProviderTestPolicy(),
            cancellationToken);

        var id = Id(
            await host.CreateUserAsync(
                "ada",
                cancellationToken,
                ""","emails":[{"value":"ada@work.example","type":"work"}]"""));

        // Act
        var patched = await host.ReadAsync(
            HttpMethod.Patch,
            "/Users/" + id,
            HttpStatusCode.OK,
            cancellationToken,
            $$"""
            {"schemas":["{{PatchSchema}}"],"Operations":[
            {"op":"add","path":"emails","value":[{"ExternalMail":"ada@partner.example"}]} ]}
            """);

        // Assert
        Assert.Equal([("work", "ada@work.example"), ("external", "ada@partner.example")], Emails(patched));
    }

    [Fact]
    public async Task Put_ElementMember_ReplacesTheTypedEmail()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new AgreementAuthority(),
            new ScimProviderTestPolicy(),
            cancellationToken);

        var id = await CreateWithExternalAsync(host, cancellationToken);

        // Act
        var replaced = await host.ReadAsync(
            HttpMethod.Put,
            "/Users/" + id,
            HttpStatusCode.OK,
            cancellationToken,
            $$"""
            {"schemas":["{{UserSchema}}"],"userName":"ada",
            "emails":[{"value":"ada@work.example","type":"work","ExternalMail":"ada@other.example"}]}
            """);

        // Assert
        Assert.Equal([("work", "ada@work.example"), ("external", "ada@other.example")], Emails(replaced));
    }

    [Fact]
    public async Task Bulk_ElementMemberInACircularCreate_CreatesTheTypedEmailAndRecordsOneUse()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var authority = new AgreementAuthority();
        await using var host = await StartAsync(authority, new ScimProviderTestPolicy(), cancellationToken);

        // Act
        var reply = await host.ReadAsync(
            HttpMethod.Post,
            "/Bulk",
            HttpStatusCode.OK,
            cancellationToken,
            $$$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
            {"method":"POST","path":"/Users","bulkId":"a","data":{"schemas":["{{{UserSchema}}}","{{{Enterprise}}}"],
            "userName":"ada","emails":[{"value":"ada@work.example","type":"work","ExternalMail":"ada@partner.example"}],
            "{{{Enterprise}}}":{"manager":{"value":"bulkId:b"} } } },
            {"method":"POST","path":"/Users","bulkId":"b","data":{"schemas":["{{{UserSchema}}}","{{{Enterprise}}}"],
            "userName":"bob","{{{Enterprise}}}":{"manager":{"value":"bulkId:a"} } } } ]}
            """);

        var first = reply
            .GetProperty("Operations")[0];

        Assert.Equal(
            "201",
            first
                .GetProperty("status")
                .GetString());

        var location = Assert.IsType<string>(
            first
                .GetProperty("location")
                .GetString(),
            exactMatch: false);

        var read = await host.ReadAsync(
            HttpMethod.Get,
            "/Users/" + location[(location.LastIndexOf('/') + 1)..],
            HttpStatusCode.OK,
            cancellationToken);

        // Assert
        Assert.Equal([("work", "ada@work.example"), ("external", "ada@partner.example")], Emails(read));

        Assert.Equal(["mail-v1 User 1"], authority.Uses);
    }

    [Fact]
    public async Task Bulk_ElementMember_RecordsOneUse()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var authority = new AgreementAuthority();
        await using var host = await StartAsync(authority, new ScimProviderTestPolicy(), cancellationToken);

        // Act
        await host.ReadAsync(
            HttpMethod.Post,
            "/Bulk",
            HttpStatusCode.OK,
            cancellationToken,
            $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
            {"method":"POST","path":"/Users","bulkId":"ada","data":{"schemas":["{{UserSchema}}"],"userName":"ada",
            "emails":[{"value":"ada@work.example","type":"work","ExternalMail":"ada@partner.example"}]} } ]}
            """);

        // Assert
        Assert.Equal(["mail-v1 User 1"], authority.Uses);
    }

    private static ScimMemberAgreement RootMailAgreement() => new(
        ScimProviderTestPolicy.TenantId,
        ScimProviderTestPolicy.SourceId,
        "client",
        ScimIdentityResourceTypes.User,
        "root-v1",
        new Dictionary<string, ScimMemberTarget>
        {
            ["ExternalMail"] = ScimMemberTarget.Element(
                "emails",
                new Dictionary<string, string> { ["type"] = "external" }),
        });

    private static string Outcome(
        JsonElement body
    ) => body.TryGetProperty("totalResults", out var total)
        ? total
            .GetInt32()
            .ToString(CultureInfo.InvariantCulture)
        : ScimType(body) ?? "none";
}
