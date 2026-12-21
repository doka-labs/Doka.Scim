using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed class ScimAttributeNotationTests
{
    private const string Core = "urn:ietf:params:scim:schemas:core:2.0:User";
    private const string Enterprise = ScimProviderTestHost.EnterpriseSchema;

    private static readonly string[] s_selectedMembers = ["id", "name", "schemas", "userName"];
    private static readonly string[] s_givenNameOnly = ["givenName"];
    private static readonly string[] s_searchSchemas = [ScimTestExchange.SearchSchema];

    [Theory]
    [InlineData("userName,name.givenName")]
    [InlineData(Core + ":userName," + Core + ":name.givenName")]
    [InlineData("USERNAME,NAME.GIVENNAME")]
    [InlineData("URN:IETF:PARAMS:SCIM:SCHEMAS:CORE:2.0:USER:UserName,Name.GivenName")]
    public async Task GetUser_AttributesInAnyNotation_ReturnsTheMinimumSetAndTheRequestedSubAttribute(
        string attributes
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var id = (await CreateAsync(host, "selected", "Sales", cancellationToken)).Id();

        // Act
        var (userStatus, user) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users/" + id + "?attributes=" + Uri.EscapeDataString(attributes),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, userStatus);
        Assert.Equal(s_selectedMembers, Members(user));
        Assert.Equal(s_givenNameOnly, Members(user.GetProperty("name")));
        Assert.Equal(id, user.Id());
        Assert.Equal(
            "selected",
            user
                .GetProperty("userName")
                .GetString());
    }

    [Theory]
    [InlineData("id,displayName,name.familyName," + Enterprise + ":department")]
    [InlineData("ID,DISPLAYNAME,NAME.FAMILYNAME,URN:IETF:PARAMS:SCIM:SCHEMAS:EXTENSION:ENTERPRISE:2.0:USER:DEPARTMENT")]
    public async Task GetUser_ExcludedAttributesInAnyNotation_OmitsOnlyThemAndKeepsTheMinimumSet(
        string excludedAttributes
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var id = (await CreateAsync(host, "excluded", "Sales", cancellationToken)).Id();

        // Act
        var (userStatus, user) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users/" + id + "?excludedAttributes=" + Uri.EscapeDataString(excludedAttributes),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, userStatus);
        Assert.Equal(id, user.Id());
        Assert.False(user.TryGetProperty("displayName", out _));
        Assert.Equal(s_givenNameOnly, Members(user.GetProperty("name")));
        Assert.False(
            user
                .GetProperty(Enterprise)
                .TryGetProperty("department", out _));

        Assert.Equal(
            "7",
            user
                .GetProperty(Enterprise)
                .GetProperty("employeeNumber")
                .GetString());

        Assert.True(user.TryGetProperty("meta", out _));
        Assert.True(user.TryGetProperty("userName", out _));
    }

    [Theory]
    [InlineData("userName eq \"match\"")]
    [InlineData(Core + ":userName eq \"match\"")]
    [InlineData("USERNAME eq \"match\"")]
    [InlineData("name.GIVENNAME eq \"Ann\"")]
    [InlineData(Enterprise + ":department eq \"Sales\"")]
    [InlineData("URN:IETF:PARAMS:SCIM:SCHEMAS:EXTENSION:ENTERPRISE:2.0:USER:Department eq \"Sales\"")]
    public async Task SearchUsers_FilterInAnyNotation_ReturnsOnlyTheMatchingUser(
        string filter
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var match = (await CreateAsync(host, "match", "Sales", cancellationToken)).Id();
        await host.CreateUserAsync("other", cancellationToken, ""","name":{"givenName":"Bo"}""");

        // Act
        var (pageStatus, page) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Users/.search",
            cancellationToken,
            JsonSerializer.Serialize(
                new
                {
                    schemas = s_searchSchemas,
                    filter,
                }));

        // Assert
        Assert.Equal(HttpStatusCode.OK, pageStatus);
        Assert.Equal(
            match,
            Assert
                .Single(
                    page
                        .GetProperty("Resources")
                        .EnumerateArray())
                .Id());
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    public async Task Send_AttributesTogetherWithExcludedAttributes_Returns400InvalidValueWithoutEffect(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var id = (await CreateAsync(host, "existing", "Sales", cancellationToken)).Id();
        var before = await host.ReadAsync(HttpMethod.Get, "/Users?sortBy=id", HttpStatusCode.OK, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);
        var (path, body) = method switch
        {
            "GET" => ("/Users/" + id, null),
            "POST" => ("/Users", $$"""{"schemas":["{{Core}}"],"userName":"created"}"""),
            "PUT" => ("/Users/" + id, $$"""{"schemas":["{{Core}}"],"userName":"replaced"}"""),
            _ => ("/Users/" + id,
                $$"""{"schemas":["{{ScimTestExchange.PatchSchema}}"],"Operations":["""
                + $$"""{"op":"replace","path":"userName","value":"patched"}]}"""),
        };

        // Act
        using var response = await host.ExchangeAsync(
            new HttpMethod(method),
            path + "?attributes=userName&excludedAttributes=displayName",
            cancellationToken,
            body);

        var error = await response.ReadJsonAsync(cancellationToken);
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users?sortBy=id", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        ScimTestExchange.AssertError(error, "400", "invalidValue", "Only one attribute projection can be specified.");
        Assert.Equal(before.GetRawText(), after.GetRawText());
        Assert.Equal(journal, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    private static Task<JsonElement> CreateAsync(
        ScimProviderTestHost host,
        string userName,
        string department,
        CancellationToken cancellationToken
    ) => host.ReadAsync(
        HttpMethod.Post,
        "/Users",
        HttpStatusCode.Created,
        cancellationToken,
        $$$"""
        {"schemas":["{{{Core}}}","{{{Enterprise}}}"],"userName":"{{{userName}}}","displayName":"Shown",
        "name":{"givenName":"Ann","familyName":"Lee"},"{{{Enterprise}}}":{"department":"{{{department}}}",
        "employeeNumber":"7"}}
        """);

    private static string[] Members(
        JsonElement element
    ) => element
        .EnumerateObject()
        .Select(member => member.Name)
        .Order(StringComparer.Ordinal)

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();
}
