namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimSuffixPathTests
{
    private const string Replacement =
        $$"""{"schemas":["{{ScimTestExchange.UserSchema}}"],"userName":"existing","displayName":"Changed"}""";

    private const string Change = $$"""{"schemas":["{{ScimTestExchange.PatchSchema}}"],"Operations":["""
        + $$"""{"op":"replace","path":"displayName","value":"Changed"}]}""";

    [Theory]
    [InlineData("GET", "/Users.scim", null)]
    [InlineData("GET", "/Users/{id}.scim", null)]
    [InlineData("GET", "/Groups.scim", null)]
    [InlineData("GET", "/Me.scim", null)]
    [InlineData("GET", "/Schemas.scim", null)]
    [InlineData("GET", "/ResourceTypes.scim", null)]
    [InlineData("POST", "/Users.scim", Replacement)]
    [InlineData("POST", "/.search.scim", $$"""{"schemas":["{{ScimTestExchange.SearchSchema}}"]}""")]
    [InlineData("POST", "/Bulk.scim", $$"""{"schemas":["{{ScimTestExchange.BulkSchema}}"],"Operations":[]}""")]
    [InlineData("PUT", "/Users/{id}.scim", Replacement)]
    [InlineData("PATCH", "/Users/{id}.scim", Change)]
    [InlineData("DELETE", "/Users/{id}.scim", null)]
    public async Task Send_PathWithTheScimSuffix_Returns404WithoutEffect(
        string method,
        string target,
        string? body
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var id = (await host.CreateUserAsync("existing", cancellationToken)).Id();
        var before = await host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Act
        using var response = await host.SendAsync(
            new HttpMethod(method),
            target.Replace("{id}", id, StringComparison.Ordinal),
            cancellationToken,
            body);

        var error = await response.ReadJsonAsync(cancellationToken);
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        ScimTestExchange.AssertError(error, "404", null, "Resource not found.");
        Assert.Equal(before.GetRawText(), after.GetRawText());
        Assert.Equal(1, await host.CountAsync<ScimUser>(cancellationToken));
        Assert.Equal(journal, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    [Fact]
    public async Task HeadUser_PathWithTheScimSuffix_Returns404WithoutBody()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var id = (await host.CreateUserAsync("existing", cancellationToken)).Id();

        // Act
        using var response = await host.SendAsync(HttpMethod.Head, "/Users/" + id + ".scim", cancellationToken);
        var content = await response.Content.ReadAsByteArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(content);
    }

    [Theory]
    [InlineData("/Users")]
    [InlineData("/Users/{id}")]
    [InlineData("/Groups")]
    [InlineData("/Schemas")]
    [InlineData("/ResourceTypes")]
    public async Task Get_SamePathWithoutTheSuffix_Returns200(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var id = (await host.CreateUserAsync("existing", cancellationToken)).Id();

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Get,
            target.Replace("{id}", id, StringComparison.Ordinal),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
