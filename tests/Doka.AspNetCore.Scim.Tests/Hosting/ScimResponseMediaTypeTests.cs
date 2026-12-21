using System.Globalization;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimResponseMediaTypeTests
{
    private static readonly string[] s_exchanges =
    [
        "GET /Users/{id}", "POST /Users", "PUT /Users/{id}", "PATCH /Users/{id}", "POST /Bulk",
        "401 GET /Users/{id}", "404 GET /Users/missing", "405 DELETE /Users", "405 POST /Users/{id}",
    ];

    private static string BulkCreation
        => $$"""{"method":"POST","path":"/Users","bulkId":"one","data":{{User("bulked")}}}""";

    public static TheoryData<string, string> AcceptOfJsonOnly()
    {
        var data = new TheoryData<string, string>();
        foreach (var exchange in s_exchanges)
        {
            data.Add(exchange, "application/json");
            data.Add(exchange, "application/json;q=0.5, application/scim+json;q=0");
        }

        data.Add("GET /Users/{id}", "APPLICATION/JSON");
        data.Add("GET /Users/{id}", "text/html, application/json;q=0.1");
        data.Add("GET /Users/{id}", "*/*;q=0.1, application/scim+json;q=0");

        return data;
    }

    public static TheoryData<string, string?> AcceptWithoutJsonPreference()
    {
        var data = new TheoryData<string, string?>();
        foreach (var exchange in s_exchanges)
        {
            data.Add(exchange, null);
            data.Add(exchange, "application/scim+json");
            data.Add(exchange, "text/plain");
        }

        foreach (var accept in (string[])
            [
                "*/*", "application/*", "application/json, application/scim+json;q=0.1",
                "application/json;q=0, application/scim+json;q=0", "application/json; charset=utf-8",
            ])
        {
            data.Add("GET /Users/{id}", accept);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(AcceptOfJsonOnly))]
    public async Task Send_AcceptAdmittingOnlyApplicationJson_AnswersAsApplicationJsonWithoutParameters(
        string exchange,
        string accept
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var id = (await host.CreateUserAsync("existing", cancellationToken)).Id();

        // Act
        using var response = await SendAsync(host, exchange, id, accept, cancellationToken);
        var answer = await response.ReadJsonAsync(cancellationToken);

        // Assert
        Assert.Equal(Status(exchange), response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.ToString());
        Assert.Contains("Accept", response.Headers.Vary, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(
            JsonValueKind.Array,
            answer.GetProperty("schemas")
                .ValueKind);
    }

    [Theory]
    [MemberData(nameof(AcceptWithoutJsonPreference))]
    public async Task Send_AcceptAdmittingScimJsonOrNeitherFormat_AnswersAsApplicationScimJsonWithoutParameters(
        string exchange,
        string? accept
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var id = (await host.CreateUserAsync("existing", cancellationToken)).Id();

        // Act
        using var response = await SendAsync(host, exchange, id, accept, cancellationToken);
        var answer = await response.ReadJsonAsync(cancellationToken);

        // Assert
        Assert.Equal(Status(exchange), response.StatusCode);
        Assert.Equal("application/scim+json", response.Content.Headers.ContentType?.ToString());
        Assert.Contains("Accept", response.Headers.Vary, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(
            JsonValueKind.Array,
            answer.GetProperty("schemas")
                .ValueKind);
    }

    [Theory]
    [InlineData("application/json")]
    [InlineData("application/scim+json")]
    public async Task PostBulk_NegotiatedMediaType_LeavesTheOperationResultsTheSame(
        string accept
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var id = (await host.CreateUserAsync("existing", cancellationToken)).Id();

        // Act
        using var response = await SendAsync(host, "POST /Bulk", id, accept, cancellationToken);
        var answer = await response.ReadJsonAsync(cancellationToken);

        // Assert
        Assert.Equal(accept, response.Content.Headers.ContentType?.ToString());
        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:BulkResponse",
            answer
                .GetProperty("schemas")[0]
                .GetString());

        Assert.Equal(
            "201",
            Assert
                .Single(
                    answer
                        .GetProperty("Operations")
                        .EnumerateArray())
                .GetProperty("status")
                .GetString());
    }

    [Fact]
    public async Task GetUser_EveryAttributeKind_EncodesSingularValuesListsAsArraysAndComplexValuesAsObjects()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var id = (await host.CreateUserAsync(
            "encoded",
            cancellationToken,
            """
                ,"displayName":"M\u00FCller","active":true,"name":{"givenName":"Ann","familyName":"Lee"},
                "emails":[{"value":"a@example.com","primary":true},{"value":"b@example.com"}]
                """.TrimEnd())).Id();

        // Act
        using var response = await host.ExchangeAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);
        using var document = JsonDocument.Parse(
            Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync(cancellationToken)));

        var user = document.RootElement;

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            JsonValueKind.String,
            user.GetProperty("userName")
                .ValueKind);

        Assert.Equal(
            "M\u00FCller",
            user
                .GetProperty("displayName")
                .GetString());

        Assert.Equal(
            JsonValueKind.True,
            user.GetProperty("active")
                .ValueKind);

        Assert.Equal(
            JsonValueKind.Array,
            user.GetProperty("schemas")
                .ValueKind);

        var emails = user.GetProperty("emails");
        Assert.Equal(JsonValueKind.Array, emails.ValueKind);
        Assert.All(emails.EnumerateArray(), email => Assert.Equal(JsonValueKind.Object, email.ValueKind));
        Assert.Equal(
            JsonValueKind.True,
            emails[0]
                .GetProperty("primary")
                .ValueKind);

        var name = user.GetProperty("name");
        Assert.Equal(JsonValueKind.Object, name.ValueKind);
        Assert.Equal(
            "Ann",
            name
                .GetProperty("givenName")
                .GetString());

        Assert.Equal(
            "Lee",
            name
                .GetProperty("familyName")
                .GetString());

        Assert.Equal(
            JsonValueKind.Object,
            user.GetProperty("meta")
                .ValueKind);
    }

    private static HttpStatusCode Status(
        string exchange
    ) => exchange switch
    {
        "POST /Users" => HttpStatusCode.Created,
        _ when char.IsAsciiDigit(exchange[0]) => (HttpStatusCode)int.Parse(
            exchange.AsSpan(0, 3),
            CultureInfo.InvariantCulture),
        _ => HttpStatusCode.OK,
    };

    private static Task<HttpResponseMessage> SendAsync(
        ScimProviderTestHost host,
        string exchange,
        string id,
        string? accept,
        CancellationToken cancellationToken
    )
    {
        var parts = exchange.Split(' ');
        var method = new HttpMethod(parts[^2]);
        var path = parts[^1]
            .Replace("{id}", id, StringComparison.Ordinal);

        var body = (method.Method, path) switch
        {
            ("POST", "/Bulk") =>
                $$"""{"schemas":["{{ScimTestExchange.BulkSchema}}"],"Operations":[{{BulkCreation}}]}""",
            ("POST", "/Users") => User("created"),
            ("POST" or "PUT", _) => User("existing"),
            ("PATCH", _) => $$"""{"schemas":["{{ScimTestExchange.PatchSchema}}"],"Operations":["""
                + $$"""{"op":"replace","path":"displayName","value":"Changed"}]}""",
            _ => null,
        };

        return host.ExchangeAsync(
            method,
            path,
            cancellationToken,
            body,
            accept: accept,
            authenticated: parts[0] != "401");
    }

    private static string User(
        string userName
    ) => $$"""{"schemas":["{{ScimTestExchange.UserSchema}}"],"userName":"{{userName}}"}""";
}
