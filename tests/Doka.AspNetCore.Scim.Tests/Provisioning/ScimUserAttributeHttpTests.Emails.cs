using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimUserAttributeHttpTests
{
    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    public async Task Write_EmailWithAnUpperCaseDomain_StoresTheDomainInLowerCaseAndKeepsTheLocalPart(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        const string emails = """[{"value":"BJensen@Mail.EXAMPLE.com","type":"work"}]""";
        var id = method == "POST"
            ? null
            : Id(await host.CreateUserAsync("bjensen", cancellationToken));

        var expected = new Dictionary<string, HttpStatusCode>(StringComparer.Ordinal)
        {
            ["POST"] = HttpStatusCode.Created,
            ["PUT"] = HttpStatusCode.OK,
            ["PATCH"] = HttpStatusCode.OK,
        }[method];

        // Act
        var (status, answer) = method switch
        {
            "POST" => await host.AnswerAsync(
                HttpMethod.Post,
                "/Users",
                cancellationToken,
                $$"""{"schemas":["{{UserSchema}}"],"userName":"bjensen","emails":{{emails}}}"""),
            "PUT" => await host.AnswerAsync(
                HttpMethod.Put,
                "/Users/" + id,
                cancellationToken,
                $$"""{"schemas":["{{UserSchema}}"],"userName":"bjensen","emails":{{emails}}}"""),
            _ => await host.AnswerAsync(
                HttpMethod.Patch,
                "/Users/" + id,
                cancellationToken,
                $$"""{"schemas":["{{PatchSchema}}"],"Operations":[{"op":"add","path":"emails","value":{{emails}}}]}"""),
        };

        var (storedStatus, stored) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + Id(answer), cancellationToken);

        // Assert
        Assert.Equal(expected, status);
        Assert.Equal(HttpStatusCode.OK, storedStatus);
        Assert.Equal("BJensen@mail.example.com", EmailValue(answer));
        Assert.Equal("BJensen@mail.example.com", EmailValue(stored));
    }

    [Theory]
    [InlineData("jo@b\u00DCro.example")]
    [InlineData("no-address-sign")]
    [InlineData("TRAILING@")]
    [InlineData("Ada@example.com")]
    public async Task PostUser_EmailWithoutAnUpperCaseAsciiDomain_KeepsTheValueAsSubmitted(
        string value
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        var created = await host.CreateUserAsync(
            "unchanged",
            cancellationToken,
            $$""","emails":[{"value":{{JsonSerializer.Serialize(value)}},"type":"home"}]""");

        var (storedStatus, stored) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + Id(created), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, storedStatus);
        Assert.Equal(value, EmailValue(stored));
    }

    [Fact]
    public async Task PostUser_EmailTypeOutsideTheCanonicalValues_StoresTheTypeAsSubmitted()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        var created = await host.CreateUserAsync(
            "schooled",
            cancellationToken,
            ""","emails":[{"value":"ada@school.example","type":"School"}]""");

        var (storedStatus, stored) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + Id(created), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, storedStatus);
        Assert.Equal("School", EmailMember(stored, "type"));
    }

    private static string? EmailValue(
        JsonElement user
    ) => EmailMember(user, "value");

    private static string? EmailMember(
        JsonElement user,
        string member
    ) => Assert
        .Single(
            user
                .GetProperty("emails")
                .EnumerateArray())
        .GetProperty(member)
        .GetString();
}
