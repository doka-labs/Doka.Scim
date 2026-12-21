using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Search;

public sealed class ScimFilterHttpTests
{
    private const string InvalidFilter = "The search filter is invalid.";

    [Theory]
    [InlineData("userName eq \"anna\"", "anna")]
    [InlineData("userName eq \"ANNA\"", "anna")]
    [InlineData("USERNAME EQ \"anna\"", "anna")]
    [InlineData("urn:ietf:params:scim:schemas:core:2.0:User:userName eq \"anna\"", "anna")]
    [InlineData("externalId eq \"A-1\"", "anna")]
    [InlineData("externalId eq \"a-1\"", "carl")]
    [InlineData("userName ne \"anna\"", "bert,carl")]
    [InlineData("displayName co \"nn\"", "anna")]
    [InlineData("displayName co \"Anna\"", "anna")]
    [InlineData("userName sw \"an\"", "anna")]
    [InlineData("userName sw \"anna\"", "anna")]
    [InlineData("userName ew \"rt\"", "bert")]
    [InlineData("userName ew \"bert\"", "bert")]
    [InlineData("title pr", "anna,carl")]
    [InlineData("title eq null", "bert")]
    [InlineData("active eq true", "anna,carl")]
    [InlineData("active eq false", "bert")]
    [InlineData("name.givenName sw \"An\"", "anna")]
    [InlineData("name.GIVENNAME Sw \"an\"", "anna")]
    [InlineData("emails.value ew \"@home.example\"", "anna,bert")]
    [InlineData("emails ew \"@home.example\"", "anna,bert")]
    [InlineData("emails co \"work.example\"", "anna")]
    [InlineData("emails[type eq \"work\" and value ew \"@home.example\"]", "bert")]
    [InlineData("emails[not (type eq \"work\")]", "anna")]
    [InlineData("title eq \"Engineer\" and userName eq \"carl\"", "")]
    [InlineData("title eq \"Engineer\" or userName eq \"carl\"", "anna,carl")]
    [InlineData("not (title pr)", "bert")]
    [InlineData("not (title pr) and userName pr", "bert")]
    [InlineData("title eq \"Engineer\" or title eq \"Lead\" and userName eq \"carl\"", "anna,carl")]
    [InlineData("(title eq \"Engineer\" or title eq \"Lead\") and userName eq \"carl\"", "carl")]
    [InlineData("title eq \"Lead\" and userName eq \"carl\" or userName eq \"bert\"", "bert,carl")]
    [InlineData("title eq \"Lead\" and (userName eq \"carl\" or userName eq \"bert\")", "carl")]
    public async Task PostSearch_FilterWithinTheGrammar_ReturnsExactlyTheMatchingUsers(
        string filter,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);

        // Act
        var (pageStatus, page) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Users/.search",
            cancellationToken,
            Search(filter));

        // Assert
        Assert.Equal(HttpStatusCode.OK, pageStatus);
        var names = page
            .GetProperty("Resources")
            .EnumerateArray()
            .Select(resource => resource
                .GetProperty("userName")
                .GetString())
            .ToArray();

        Assert.Equal(expected, string.Join(",", names));
        Assert.Equal(
            names.Length,
            page
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Theory]
    [InlineData("userName regex \"anna\"")]
    [InlineData("userName eq")]
    [InlineData("userName")]
    [InlineData("userName eq \"anna\" and")]
    [InlineData("userName eq \"anna\" xor title pr")]
    [InlineData("not userName pr")]
    [InlineData("(userName pr")]
    [InlineData("emails[type eq \"work\"")]
    [InlineData("emails[]")]
    [InlineData("1userName pr")]
    [InlineData("name..givenName pr")]
    [InlineData("name.givenName.first pr")]
    [InlineData("userName eq 'anna'")]
    [InlineData("userName eq anna")]
    [InlineData("active eq TRUE")]
    [InlineData("userName eq 01")]
    [InlineData("userName  eq \"anna\"")]
    public async Task GetSearch_FilterOutsideTheGrammar_Returns400InvalidFilter(
        string filter
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Get,
            "/Users?filter=" + Uri.EscapeDataString(filter),
            cancellationToken);

        var error = await response.ReadJsonAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        ScimTestExchange.AssertError(error, "400", "invalidFilter", InvalidFilter);
    }

    [Theory]
    [InlineData("name eq \"Anna\"")]
    [InlineData("name sw \"A\"")]
    public async Task PostSearch_ComparisonOfASingleComplexAttributeWithoutSubAttribute_Returns400InvalidFilter(
        string filter
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Post, "/Users/.search", cancellationToken, Search(filter));

        var error = await response.ReadJsonAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        ScimTestExchange.AssertError(
            error,
            "400",
            "invalidFilter",
            "The selector is incompatible with its element schema.");
    }

    private static string Search(
        string filter
    ) => JsonSerializer.Serialize(
        new
        {
            schemas = new[] { ScimTestExchange.SearchSchema },
            sortBy = "userName",
            filter,
        });

    private static async Task<ScimProviderTestHost> StartAsync(
        CancellationToken cancellationToken
    )
    {
        var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        await host.CreateUserAsync(
            "carl",
            cancellationToken,
            """
            ,"externalId":"a-1","title":"Lead","displayName":"Carl","active":true
            """);

        await host.CreateUserAsync(
            "anna",
            cancellationToken,
            """
            ,"externalId":"A-1","title":"Engineer","displayName":"Anna","active":true,"name":{"givenName":"Anna"},
             "emails":[{"type":"work","value":"anna@work.example"},{"type":"home","value":"anna@home.example"}]
            """);

        await host.CreateUserAsync(
            "bert",
            cancellationToken,
            """
            ,"displayName":"Bert","active":false,"emails":[{"type":"work","value":"bert@home.example"}]
            """);

        return host;
    }
}
