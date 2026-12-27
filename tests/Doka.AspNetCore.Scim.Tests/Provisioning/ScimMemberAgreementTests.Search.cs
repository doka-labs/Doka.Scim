using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimMemberAgreementTests
{
    private const string SearchSchema = "urn:ietf:params:scim:api:messages:2.0:SearchRequest";

    private const string PartnerWithTheTarget = $$$"""
        {"schemas":["{{{UserSchema}}}","{{{Contact}}}"],"userName":"ada",
        "{{{Contact}}}":{"externalEmail":"ada@partner.example"}}
        """;

    private const string PartnerWithTheMember =
        $$"""{"schemas":["{{UserSchema}}"],"userName":"ada","ExternalMail":"ada@partner.example"}""";

    [Theory]
    [InlineData("emails.ExternalMail eq \\\"ada@partner.example\\\"")]
    [InlineData("emails[ExternalMail eq \\\"ada@partner.example\\\"]")]
    public async Task Search_FilterOnTheElementMember_FindsTheUser(
        string filter
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new AgreementAuthority(),
            new ScimProviderTestPolicy(),
            cancellationToken);

        await CreateWithExternalAsync(host, cancellationToken);
        await host.CreateUserAsync(
            "bob",
            cancellationToken,
            ""","emails":[{"value":"ada@partner.example","type":"work"}]""");

        // Act
        var found = await host.ReadAsync(
            HttpMethod.Post,
            "/Users/.search",
            HttpStatusCode.OK,
            cancellationToken,
            $$"""{"schemas":["{{SearchSchema}}"],"filter":"{{filter}}"}""");

        // Assert
        Assert.Equal(
            ["ada"],
            found
                .GetProperty("Resources")
                .EnumerateArray()
                .Select(user => user
                    .GetProperty("userName")
                    .GetString())
                .ToArray());
    }

    [Fact]
    public async Task Search_ElementMemberInTheUrl_IsRefusedLikeTheEmail()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new AgreementAuthority(),
            new ScimProviderTestPolicy(),
            cancellationToken);

        // Act
        var (status, body) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?filter=" + Uri.EscapeDataString("emails.ExternalMail eq \"ada@partner.example\""),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Equal("sensitive", ScimType(body));
    }

    [Fact]
    public async Task Search_AttributesNamingTheElementMember_ReturnTheEmails()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new AgreementAuthority(),
            new ScimProviderTestPolicy(),
            cancellationToken);

        await CreateWithExternalAsync(host, cancellationToken);

        // Act
        var found = await host.ReadAsync(
            HttpMethod.Get,
            "/Users?attributes=emails.ExternalMail",
            HttpStatusCode.OK,
            cancellationToken);

        // Assert
        var user = found
            .GetProperty("Resources")[0];

        Assert.Equal([("work", "ada@work.example"), ("external", "ada@partner.example")], Emails(user));

        Assert.False(user.TryGetProperty("userName", out _));
    }

    [Theory]
    [InlineData("/Users?excludedAttributes=emails.ExternalMail")]
    [InlineData("/Users?sortBy=emails.ExternalMail")]
    public async Task Search_ExcludingOrSortingByTheElementMember_IsRejected(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new AgreementAuthority(),
            new ScimProviderTestPolicy(),
            cancellationToken);

        // Act
        var (status, body) = await host.AnswerAsync(HttpMethod.Get, path, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("invalidValue", ScimType(body));
    }

    [Fact]
    public async Task Get_AttributesNamingTheElementMember_ReturnTheEmails()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new AgreementAuthority(),
            new ScimProviderTestPolicy(),
            cancellationToken);

        var id = await CreateWithExternalAsync(host, cancellationToken);

        // Act
        var read = await host.ReadAsync(
            HttpMethod.Get,
            "/Users/" + id + "?attributes=emails.ExternalMail",
            HttpStatusCode.OK,
            cancellationToken);

        // Assert
        Assert.Equal([("work", "ada@work.example"), ("external", "ada@partner.example")], Emails(read));

        Assert.False(read.TryGetProperty("userName", out _));
    }

    [Theory]
    [InlineData(PartnerWithTheTarget)]
    [InlineData(PartnerWithTheMember)]
    public async Task Post_PartnerWithoutTheTargetGrant_Returns403AndStoresNothing(
        string partner
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            ChannelGrant = type => ScimTestChannels.Except(type, _ => false, IsExternalEmail),
        };

        await using var host = await StartPartnerHostAsync(policy, cancellationToken);

        // Act
        var (status, body) = await host.AnswerAsync(HttpMethod.Post, "/Partners", cancellationToken, partner);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, status);
        ScimTestExchange.AssertError(body, "403", null, "Attribute write denied.");
        Assert.Equal(0, await host.CountAsync<ScimUser>(cancellationToken));
        Assert.Equal(0, await host.CountAsync<ScimResourceRecord>(cancellationToken));
        Assert.Equal(0, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    [Theory]
    [InlineData(PartnerWithTheTarget)]
    [InlineData(PartnerWithTheMember)]
    public async Task Post_PartnerWithTheTargetGrant_StoresTheExternalEmail(
        string partner
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartPartnerHostAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        var (status, body) = await host.AnswerAsync(HttpMethod.Post, "/Partners", cancellationToken, partner);

        // Assert
        Assert.Equal(HttpStatusCode.Created, status);
        Assert.Equal(
            "ada@partner.example",
            body
                .GetProperty(Contact)
                .GetProperty("externalEmail")
                .GetString());

        Assert.Equal(1, await host.CountAsync<ScimUser>(user => user.UserName == "ada", cancellationToken));
    }

    [Fact]
    public async Task Post_MemberAgreementThatBecomesAmbiguousAfterTheStart_IsUnavailable()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        string[] client = ["other"];
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy
            {
                ConfigureServices = services =>
                {
                    services.AddSingleton<IScimClientAgreementAuthority>(new AgreementAuthority());
                    services.AddSingleton(MailAgreement());

                    // WHY: Scoped, so that the second agreement names the same client only after the start check.
                    services.AddScoped(_ => MailAgreement(client[0]));
                },
            },
            cancellationToken);

        client[0] = "client";

        // Act
        var (status, _) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Users",
            cancellationToken,
            $$"""{"schemas":["{{UserSchema}}"],"userName":"ada"}""");

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
    }

    [Fact]
    public async Task Post_DuplicateAgreementThatBecomesAmbiguousAfterTheStart_IsUnavailable()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        string[] client = ["other"];
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy
            {
                ConfigureServices = services =>
                {
                    services.AddSingleton<IScimClientAgreementAuthority>(new AgreementAuthority());
                    services.AddSingleton(UserNameAgreement("client"));

                    // WHY: Scoped, so that the second agreement names the same client only after the start check.
                    services.AddScoped(_ => UserNameAgreement(client[0]));
                },
            },
            cancellationToken);

        client[0] = "client";

        // Act
        var (status, _) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Users",
            cancellationToken,
            $$"""{"schemas":["{{UserSchema}}"],"userName":"ada"}""");

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
    }

    private static ScimDuplicateAgreement UserNameAgreement(
        string client
    ) => new(
        ScimProviderTestPolicy.TenantId,
        ScimProviderTestPolicy.SourceId,
        client,
        "POST",
        "/Users",
        "names-v1",
        new Dictionary<string, ScimDuplicateChoice> { ["/userName"] = ScimDuplicateChoice.Last });
}
