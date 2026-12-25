using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimMemberAgreementTests
{
    [Theory]
    [InlineData("emails.ExternalMail pr", "ada,bob")]
    [InlineData("emails.ExternalMail ne \\\"ada@partner.example\\\"", "bob")]
    [InlineData("not (emails.ExternalMail eq \\\"ada@partner.example\\\")", "bob,carl")]
    public async Task Search_OperatorOnAnElementMember_FindsUsersByTheAgreedElement(
        string filter,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new AgreementAuthority(),
            new ScimProviderTestPolicy(),
            cancellationToken);

        await host.CreateUserAsync("ada", cancellationToken, MailMember("ada@partner.example"));
        await host.CreateUserAsync("bob", cancellationToken, MailMember("bob@partner.example"));
        await host.CreateUserAsync(
            "carl",
            cancellationToken,
            ""","emails":[{"value":"carl@work.example","type":"work"}]""");

        // Act
        var found = await host.ReadAsync(
            HttpMethod.Post,
            "/Users/.search",
            HttpStatusCode.OK,
            cancellationToken,
            $$"""{"schemas":["{{SearchSchema}}"],"filter":"{{filter}}"}""");

        // Assert
        Assert.Equal(expected, UserNames(found));
    }

    [Theory]
    [InlineData("ExternalMail pr", "ada,bob")]
    [InlineData("ExternalMail ne \\\"ada@partner.example\\\"", "bob")]
    [InlineData("not (ExternalMail eq \\\"ada@partner.example\\\")", "bob,carl")]
    public async Task Search_OperatorOnAnAttributeMember_FindsPartnersLikeTheTarget(
        string filter,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartPartnerHostAsync(new ScimProviderTestPolicy(), cancellationToken);
        foreach (var (name, mail) in new[] { ("ada", "ada@partner.example"), ("bob", "bob@partner.example") })
        {
            await host.ReadAsync(
                HttpMethod.Post,
                "/Partners",
                HttpStatusCode.Created,
                cancellationToken,
                $$"""{"schemas":["{{UserSchema}}"],"userName":"{{name}}","ExternalMail":"{{mail}}"}""");
        }

        await host.ReadAsync(
            HttpMethod.Post,
            "/Partners",
            HttpStatusCode.Created,
            cancellationToken,
            $$"""{"schemas":["{{UserSchema}}"],"userName":"carl"}""");

        // Act
        var found = await host.ReadAsync(
            HttpMethod.Post,
            "/Partners/.search",
            HttpStatusCode.OK,
            cancellationToken,
            $$"""{"schemas":["{{SearchSchema}}"],"filter":"{{filter}}"}""");

        // Assert
        Assert.Equal(expected, UserNames(found));
    }

    [Fact]
    public async Task Search_TwoMembersOfOneElementJoinedByAnd_MustHoldForTheSameElement()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartContactHostAsync(cancellationToken);
        await CreateContactNamedAsync(
            host,
            "ada",
            ""","addresses":[{"type":"external","streetAddress":"Main 1","locality":"Linz"}]""",
            cancellationToken);

        await CreateContactNamedAsync(
            host,
            "bob",
            """
            ,"addresses":[{"type":"external","streetAddress":"Main 1"},{"type":"external","locality":"Linz"}]
            """,
            cancellationToken);

        // Act
        var found = await host.ReadAsync(
            HttpMethod.Post,
            "/Contacts/.search",
            HttpStatusCode.OK,
            cancellationToken,
            $$"""
            {"schemas":["{{SearchSchema}}"],
            "filter":"ExternalStreet eq \"Main 1\" and userName pr and ExternalCity eq \"Linz\""}
            """);

        // Assert
        Assert.Equal("ada", UserNames(found));
    }

    [Fact]
    public async Task Search_CursorAfterTheAgreementVersionChanged_Continues()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        string[] agreed = [Contact + ":externalEmail", "v1"];
        var mounted = new ScimProviderTestPolicy
        {
            MountedTypes = [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group, s_partner],
            ConfigureServices = services =>
            {
                services.AddSingleton<IScimClientAgreementAuthority>(new AgreementAuthority());

                // WHY: Scoped, so that a target or version changed between two pages reaches the next page.
                services.AddScoped(_ => new ScimMemberAgreement(
                    ScimProviderTestPolicy.TenantId,
                    ScimProviderTestPolicy.SourceId,
                    "client",
                    s_partner,
                    agreed[1],
                    new Dictionary<string, ScimMemberTarget>
                    {
                        ["ExternalMail"] = ScimMemberTarget.AttributePath(agreed[0]),
                    }));
            },
        };

        mounted.ProvisionedTypes.Add(s_partner.Name);
        await using var host = await ScimProviderTestHost.StartAsync(mounted, cancellationToken);
        foreach (var name in new[] { "ada", "bob" })
        {
            await host.ReadAsync(
                HttpMethod.Post,
                "/Partners",
                HttpStatusCode.Created,
                cancellationToken,
                $$"""{"schemas":["{{UserSchema}}"],"userName":"{{name}}","ExternalMail":"{{name}}@partner.example"}""");
        }

        const string query = "/Partners?count=1&filter=ExternalMail%20pr&cursor=";
        var first = await host.ReadAsync(HttpMethod.Get, query, HttpStatusCode.OK, cancellationToken);
        var cursor = first
                .GetProperty("nextCursor")
                .GetString()
            ?? throw new InvalidOperationException("The first page has no cursor.");

        agreed[1] = "v2";

        // Act
        var (status, body) = await host.AnswerAsync(
            HttpMethod.Get,
            query + Uri.EscapeDataString(cursor),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Null(ScimType(body));
    }

    [Fact]
    public async Task Search_CursorAfterTheMappedTargetChanged_RejectsTheCursor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        string[] agreed = [Contact + ":externalEmail", "v1"];
        var mounted = new ScimProviderTestPolicy
        {
            MountedTypes = [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group, s_partner],
            ConfigureServices = services =>
            {
                services.AddSingleton<IScimClientAgreementAuthority>(new AgreementAuthority());

                // WHY: Scoped, so that a target or version changed between two pages reaches the next page.
                services.AddScoped(_ => new ScimMemberAgreement(
                    ScimProviderTestPolicy.TenantId,
                    ScimProviderTestPolicy.SourceId,
                    "client",
                    s_partner,
                    agreed[1],
                    new Dictionary<string, ScimMemberTarget>
                    {
                        ["ExternalMail"] = ScimMemberTarget.AttributePath(agreed[0]),
                    }));
            },
        };

        mounted.ProvisionedTypes.Add(s_partner.Name);
        await using var host = await ScimProviderTestHost.StartAsync(mounted, cancellationToken);
        foreach (var name in new[] { "ada", "bob" })
        {
            await host.ReadAsync(
                HttpMethod.Post,
                "/Partners",
                HttpStatusCode.Created,
                cancellationToken,
                $$"""{"schemas":["{{UserSchema}}"],"userName":"{{name}}","ExternalMail":"{{name}}@partner.example"}""");
        }

        const string query = "/Partners?count=1&filter=ExternalMail%20pr&cursor=";
        var first = await host.ReadAsync(HttpMethod.Get, query, HttpStatusCode.OK, cancellationToken);
        var cursor = first
                .GetProperty("nextCursor")
                .GetString()
            ?? throw new InvalidOperationException("The first page has no cursor.");

        agreed[0] = "displayName";

        // Act
        var (status, body) = await host.AnswerAsync(
            HttpMethod.Get,
            query + Uri.EscapeDataString(cursor),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("invalidCursor", ScimType(body));
    }

    private static Task<JsonElement> CreateContactNamedAsync(
        ScimProviderTestHost host,
        string name,
        string members,
        CancellationToken cancellationToken
    ) => host.ReadAsync(
        HttpMethod.Post,
        "/Contacts",
        HttpStatusCode.Created,
        cancellationToken,
        $$"""
        {"schemas":["{{UserSchema}}","{{Channels}}"],"userName":"{{name}}"{{members.Trim()}} }
        """);

    private static string MailMember(
        string mail
    ) => $$""","emails":[{"value":"{{mail}}","type":"work","ExternalMail":"{{mail}}"}]""";

    private static string UserNames(
        JsonElement found
    ) => string.Join(
        ",",
        found
            .GetProperty("Resources")
            .EnumerateArray()
            .Select(resource => resource
                .GetProperty("userName")
                .GetString())
            .Order(StringComparer.Ordinal)
            .ToArray());
}
