using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed class ScimResourceTargetTests
{
    private const string Replacement = $$"""{"schemas":["{{ScimTestExchange.UserSchema}}"],"userName":"replacement"}""";

    private const string Patch = $$"""{"schemas":["{{ScimTestExchange.PatchSchema}}"],"Operations":["""
        + """{"op":"replace","path":"userName","value":"replacement"}]}""";

    [Theory]
    [InlineData("GET")]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task Send_ExternalIdInPlaceOfTheId_Returns404AndKeepsTheUser(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var created = await host.CreateUserAsync("subject", cancellationToken, ""","externalId":"hr-4711" """);

        // Act
        var (status, _) = await host.AnswerAsync(
            new HttpMethod(method),
            "/Users/hr-4711",
            cancellationToken,
            method switch
            {
                "PUT" => Replacement,
                "PATCH" => Patch,
                _ => null,
            });

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, status);
        var after = await host.ReadAsync(
            HttpMethod.Get,
            "/Users/" + created.Id(),
            HttpStatusCode.OK,
            cancellationToken);

        Assert.Equal(created.GetRawText(), after.GetRawText());
    }

    [Theory]
    [InlineData("If-None-Match", "*")]
    [InlineData("If-Match", "*")]
    [InlineData("If-Match", "\"stale\"")]
    public async Task PutUser_UnknownIdWithAPrecondition_Returns404WithoutCreating(
        string header,
        string value
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        using var request = new HttpRequestMessage(
            HttpMethod.Put,
            new Uri(ScimProviderTestHost.BasePath + "/Users/unknown", UriKind.Relative));

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "client");
        request.Headers.TryAddWithoutValidation(header, value);
        request.Content = new StringContent(Replacement, Encoding.UTF8, "application/scim+json");

        // Act
        using var response = await host.Client.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(0, await host.CountAsync<ScimUser>(cancellationToken));
        Assert.Equal(0, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    [Theory]
    [InlineData("https://user@scim.example/scim/v2/Users/")]
    [InlineData("https://user:secret@scim.example/scim/v2/Users/")]
    [InlineData("https://@scim.example/scim/v2/Users/")]
    public async Task PostGroup_MemberReferenceWithUserInfo_Returns400InvalidValueWithoutEffect(
        string prefix
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var user = await host.CreateUserAsync("subject", cancellationToken);
        var group = $$"""
            {"schemas":["{{ScimTestExchange.GroupSchema}}"],"displayName":"team",
             "members":[{"$ref":"{{prefix + user.Id()}}"}]}
            """;

        // Act
        var (status, error) = await host.AnswerAsync(HttpMethod.Post, "/Groups", cancellationToken, group);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(
            "invalidValue",
            error
                .GetProperty("scimType")
                .GetString());

        Assert.Equal(0, await host.CountAsync<ScimGroup>(cancellationToken));
    }

    [Fact]
    public async Task GetUsers_OneMatch_DoesNotSendTheVersionOfTheElementAsEntityTag()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        await host.CreateUserAsync("subject", cancellationToken);

        // Act
        using var response = await host.ExchangeAsync(HttpMethod.Get, "/Users", cancellationToken);

        // Assert
        var list = await response.ReadJsonAsync(cancellationToken);
        Assert.NotNull(
            list
                .GetProperty("Resources")[0]
                .Version());

        Assert.Null(response.Headers.ETag);
    }

    [Fact]
    public async Task GetUsers_IfNoneMatchWithTheVersionOfTheElement_ReturnsTheList()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var user = await host.CreateUserAsync("subject", cancellationToken);
        using var request = ListRequest("If-None-Match", user.Version());

        // Act
        using var response = await host.Client.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task GetUsers_IfMatchWithTheVersionOfTheElement_Returns412()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var user = await host.CreateUserAsync("subject", cancellationToken);
        using var request = ListRequest("If-Match", user.Version());

        // Act
        using var response = await host.Client.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
    }

    private static HttpRequestMessage ListRequest(
        string header,
        string? condition
    )
    {
        var request = new HttpRequestMessage(
            HttpMethod.Get,
            new Uri(ScimProviderTestHost.BasePath + "/Users", UriKind.Relative));

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "client");
        request.Headers.TryAddWithoutValidation(header, condition);

        return request;
    }
}
