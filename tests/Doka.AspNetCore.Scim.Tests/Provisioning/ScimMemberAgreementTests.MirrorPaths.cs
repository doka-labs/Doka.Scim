using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimMemberAgreementTests
{
    private const string MirroredWork =
        """[{"type":"work","value":"ada@work.example","ExternalMail":"ada@partner.example"}]""";

    [Fact]
    public async Task Post_MirroringClient_ResponseShowsItsMember()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var mirror = await MirrorHost.StartAsync(cancellationToken);

        // Act
        var created = await mirror.Host.CreateUserAsync("ada", cancellationToken, WorkWithMember.Trim());

        // Assert
        Assert.Equal(MirroredWork, Canonical(created.GetProperty("emails")));
    }

    [Fact]
    public async Task Patch_MirroringClientThroughAFilteredMemberPath_ShowsTheMemberInTheSelectedElement()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var mirror = await MirrorHost.StartAsync(cancellationToken);
        var id = Id(
            await mirror.Host.CreateUserAsync(
                "ada",
                cancellationToken,
                ""","emails":[{"value":"ada@work.example","type":"work"}]"""));

        // Act
        var patched = await mirror.Host.ReadAsync(
            HttpMethod.Patch,
            "/Users/" + id,
            HttpStatusCode.OK,
            cancellationToken,
            Replace("emails[type eq \\\"work\\\"].ExternalMail", "\"ada@partner.example\""));

        var read = await mirror.Host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken);

        // Assert
        Assert.Equal(
            (MirroredWork, MirroredWork),
            (Canonical(patched.GetProperty("emails")), Canonical(read.GetProperty("emails"))));
    }

    [Fact]
    public async Task Search_MirroringClient_PageShowsItsMember()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var mirror = await MirrorHost.StartAsync(cancellationToken);
        await mirror.Host.CreateUserAsync("ada", cancellationToken, WorkWithMember.Trim());

        // Act
        var found = await mirror.Host.ReadAsync(
            HttpMethod.Post,
            "/Users/.search",
            HttpStatusCode.OK,
            cancellationToken,
            $$"""{"schemas":["{{SearchSchema}}"],"filter":"emails.ExternalMail eq \"ada@partner.example\""}""");

        // Assert
        Assert.Equal(
            MirroredWork,
            Canonical(
                found
                    .GetProperty("Resources")[0]
                    .GetProperty("emails")));
    }

    [Fact]
    public async Task Bulk_MirroringClient_ResponseShowsItsMember()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var mirror = await MirrorHost.StartAsync(cancellationToken);

        // Act
        var reply = await mirror.Host.ReadAsync(
            HttpMethod.Post,
            "/Bulk",
            HttpStatusCode.OK,
            cancellationToken,
            $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
            {"method":"POST","path":"/Users","bulkId":"ada","data":{"schemas":["{{UserSchema}}"],"userName":"ada"
            {{WorkWithMember.Trim()}} } } ]}
            """);

        // Assert
        Assert.Equal(
            MirroredWork,
            Canonical(
                reply
                    .GetProperty("Operations")[0]
                    .GetProperty("response")
                    .GetProperty("emails")));
    }

    [Fact]
    public async Task Put_RootMemberOfAnExtensionTarget_RoundTripsWithoutTheExtension()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var mounted = new ScimProviderTestPolicy
        {
            MountedTypes = [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group, s_partner],
        };

        mounted.ProvisionedTypes.Add(s_partner.Name);
        await using var mirror = await MirrorHost.StartAsync(
            cancellationToken,
            mounted,
            new ScimMemberAgreement(
                ScimProviderTestPolicy.TenantId,
                ScimProviderTestPolicy.SourceId,
                "client",
                s_partner,
                "v1",
                new Dictionary<string, ScimMemberTarget>
                {
                    ["ExternalMail"] = ScimMemberTarget.AttributePath(Contact + ":externalEmail"),
                }) { MirrorInResponses = true });

        var id = Id(await CreatePartnerAsync(mirror.Host, cancellationToken));
        var before = await mirror.Host.ReadAsync(
            HttpMethod.Get,
            "/Partners/" + id,
            HttpStatusCode.OK,
            cancellationToken);

        // Act
        await mirror.Host.ReadAsync(
            HttpMethod.Put,
            "/Partners/" + id,
            HttpStatusCode.OK,
            cancellationToken,
            WithoutMeta(before));

        var after = await mirror.Host.ReadAsync(
            HttpMethod.Get,
            "/Partners/" + id,
            HttpStatusCode.OK,
            cancellationToken);

        mirror.Authority.Client = "other";
        var standard = await mirror.Host.ReadAsync(
            HttpMethod.Get,
            "/Partners/" + id,
            HttpStatusCode.OK,
            cancellationToken);

        // Assert
        Assert.Equal(before.GetRawText(), after.GetRawText());
        Assert.DoesNotContain(
            Contact,
            before
                .GetProperty("schemas")
                .EnumerateArray()
                .Select(schema => schema.GetString()));

        Assert.Equal(
            ("ada@partner.example", false, "ada@partner.example"),
            (Text(before, "ExternalMail"), before.TryGetProperty(Contact, out _), standard
                .GetProperty(Contact)
                .GetProperty("externalEmail")
                .GetString()));
    }

    [Fact]
    public async Task Bulk_MirroringClientInACircularCreate_ResponseShowsItsMember()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var mirror = await MirrorHost.StartAsync(cancellationToken);

        // Act
        var reply = await mirror.Host.ReadAsync(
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
            "userName":"bob","emails":[{"value":"bob@work.example","type":"work","ExternalMail":"bob@partner.example"}],
            "{{{Enterprise}}}":{"manager":{"value":"bulkId:a"} } } } ]}
            """);

        // Assert
        Assert.Equal(
            """[{"type":"work","value":"bob@work.example","ExternalMail":"bob@partner.example"}]""",
            Canonical(
                reply
                    .GetProperty("Operations")[1]
                    .GetProperty("response")
                    .GetProperty("emails")));

        Assert.Equal(
            MirroredWork,
            Canonical(
                reply
                    .GetProperty("Operations")[0]
                    .GetProperty("response")
                    .GetProperty("emails")));
    }

    [Fact]
    public async Task Delete_ResourceWithRecordedCarriers_RemovesTheResource()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var mirror = await MirrorHost.StartAsync(cancellationToken);
        var id = Id(await mirror.Host.CreateUserAsync("ada", cancellationToken, WorkWithMember.Trim()));

        // Act
        var (status, _) = await mirror.Host.AnswerAsync(HttpMethod.Delete, "/Users/" + id, cancellationToken);
        var (after, _) = await mirror.Host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal((HttpStatusCode.NoContent, HttpStatusCode.NotFound), (status, after));
    }

    [Fact]
    public async Task Delete_ResourceWithRecordedCarriersInANoTrackingHost_RemovesTheResource()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var mirror = await MirrorHost.StartAsync(
            cancellationToken,
            new ScimProviderTestPolicy { QueryTracking = QueryTrackingBehavior.NoTracking });

        var id = Id(await mirror.Host.CreateUserAsync("ada", cancellationToken, WorkWithMember.Trim()));

        // Act
        var (status, _) = await mirror.Host.AnswerAsync(HttpMethod.Delete, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, status);
    }

    [Fact]
    public async Task Get_WithAnAgreementThatDoesNotMirror_AsksTheAuthorityOnce()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var authority = new AgreementAuthority();
        await using var host = await StartAsync(authority, new ScimProviderTestPolicy(), cancellationToken);
        var id = Id(await host.CreateUserAsync("ada", cancellationToken));
        var before = authority.Identifications;

        // Act
        await host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken);

        // Assert
        Assert.Equal(1, authority.Identifications - before);
    }
}
