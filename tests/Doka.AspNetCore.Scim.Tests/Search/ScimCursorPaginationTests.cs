using System.Globalization;
using Doka.AspNetCore.Scim.Tests.Hosting;
using Microsoft.AspNetCore.WebUtilities;

namespace Doka.AspNetCore.Scim.Tests.Search;

public sealed partial class ScimCursorPaginationTests
{
    private const string InvalidCursor = "The continuation is invalid.";
    private const string InvalidCount = "The requested cursor count is invalid.";

    private static readonly ScimAuthenticationScheme s_bearer = new("oauthbearertoken", "Bearer", "Test bearer token.");

    [Theory]
    [InlineData("/Users?cursor=&count=2&sortBy=userName")]
    [InlineData("/Users?count=2&sortBy=userName")]
    public async Task GetUsers_EmptyOrOmittedCursor_ReturnsTheFirstPageWithoutPreviousCursor(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(null, cancellationToken);

        // Act
        var (pageStatus, page) = await host.AnswerAsync(HttpMethod.Get, target, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, pageStatus);
        Assert.Equal(["alice", "bob"], UserNames(page));
        Assert.Equal(3, Integer(page, "totalResults"));
        Assert.Equal(2, Integer(page, "itemsPerPage"));
        Assert.True(page.TryGetProperty("nextCursor", out _));
        Assert.False(page.TryGetProperty("previousCursor", out _));
        Assert.False(page.TryGetProperty("startIndex", out _));
    }

    [Theory]
    [InlineData("never-issued")]
    [InlineData("dsc2.AAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public async Task GetUsers_CursorThatWasNeverIssued_Returns400InvalidCursor(
        string cursor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(null, cancellationToken);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Get,
            "/Users?count=2&sortBy=userName&cursor=" + cursor,
            cancellationToken);

        var text = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        AssertError(text, HttpStatusCode.BadRequest, "invalidCursor", InvalidCursor);
    }

    [Theory]
    [InlineData("Az09-._~")]
    [InlineData("-")]
    [InlineData("~")]
    public async Task GetUsers_IgnoredCursorOfUnreservedCharacters_ReturnsTheIndexPage(
        string cursor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new ScimSearchOptions { MixedMethodPreference = ScimPaginationMethod.Offset },
            cancellationToken);

        // Act
        var (pageStatus, page) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?startIndex=2&count=1&sortBy=userName&cursor=" + cursor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, pageStatus);
        Assert.Equal(["bob"], UserNames(page));
        Assert.Equal(2, Integer(page, "startIndex"));
    }

    [Theory]
    [InlineData("Az09-._~%2F")]
    [InlineData("%2B")]
    [InlineData("a%3Db")]
    [InlineData("a%25b")]
    public async Task GetUsers_IgnoredCursorWithAReservedCharacter_Returns400InvalidCursor(
        string cursor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new ScimSearchOptions { MixedMethodPreference = ScimPaginationMethod.Offset },
            cancellationToken);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Get,
            "/Users?startIndex=2&count=1&sortBy=userName&cursor=" + cursor,
            cancellationToken);

        var text = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        AssertError(text, HttpStatusCode.BadRequest, "invalidCursor", InvalidCursor);
    }

    [Fact]
    public async Task GetUsers_TraversalInBothDirections_IssuesOpaqueCursorsOfUnreservedCharacters()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(null, cancellationToken);
        var first = await host.ReadAsync(
            HttpMethod.Get,
            "/Users?count=1&sortBy=userName",
            HttpStatusCode.OK,
            cancellationToken);

        // Act
        var (middleStatus, middle) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?count=1&sortBy=userName&cursor=" + Text(first, "nextCursor"),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, middleStatus);
        var boundaries = new[] { first, middle }
            .SelectMany(page => page
                .GetProperty("Resources")
                .EnumerateArray())
            .SelectMany(resource => new[] { Text(resource, "id"), Text(resource, "userName") })
            .ToArray();

        foreach (var cursor in new[]
            {
                Text(first, "nextCursor"), Text(middle, "previousCursor"), Text(middle, "nextCursor"),
            })
        {
            Assert.Matches("^[A-Za-z0-9._~-]+$", cursor);
            var encoded = cursor.IndexOf('.', StringComparison.Ordinal) + 1;
            var wire = WebEncoders.Base64UrlDecode(cursor[encoded..]);

            // WHY: The boundaries enter the state only in derived form, so they would not show even in a readable
            // state; the names of the state's members would.
            foreach (var member in new[] { "\"Binding\"", "\"Revision\"", "\"Position\"" })
            {
                Assert.Equal(
                    -1,
                    wire
                        .AsSpan()
                        .IndexOf(Encoding.UTF8.GetBytes(member)));
            }

            foreach (var boundary in boundaries)
            {
                // WHY: Only the part before the encoded state is readable. Inside the Base64 text a short value such
                // as a user name can appear by chance, so the encoded state is checked as decoded bytes instead.
                Assert.DoesNotContain(boundary, cursor[..encoded], StringComparison.Ordinal);
                Assert.Equal(
                    -1,
                    wire
                        .AsSpan()
                        .IndexOf(Encoding.UTF8.GetBytes(boundary)));
            }
        }
    }

    [Theory]
    [InlineData("-1", 0)]
    [InlineData("-90000000000000000000000", 0)]
    [InlineData("0", 0)]
    [InlineData("1", 1)]
    public async Task GetUsers_NegativeOrZeroCount_ReturnsTheTotalAndANextCursorWithoutResources(
        string count,
        int expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(null, cancellationToken);

        // Act
        var (pageStatus, page) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?sortBy=userName&count=" + count,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, pageStatus);
        Assert.Equal(3, Integer(page, "totalResults"));
        Assert.Equal(expected, Integer(page, "itemsPerPage"));
        Assert.Equal(
            expected,
            page.TryGetProperty("Resources", out var resources)
                ? resources.GetArrayLength()
                : 0);

        Assert.True(page.TryGetProperty("nextCursor", out _));
    }

    [Fact]
    public async Task GetUsers_CountEqualToTheMaximumPageSize_ReturnsThatManyResources()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new ScimSearchOptions
            {
                DefaultPageSize = 2,
                MaximumPageSize = 2,
            },
            cancellationToken);

        // Act
        var (pageStatus, page) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?count=2&sortBy=userName",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, pageStatus);
        Assert.Equal(["alice", "bob"], UserNames(page));
        Assert.True(page.TryGetProperty("nextCursor", out _));
    }

    [Theory]
    [InlineData("/Users?count=3&sortBy=userName")]
    [InlineData("/Users?cursor=&count=3&sortBy=userName")]
    public async Task GetUsers_CountAboveTheMaximumPageSize_Returns400InvalidCount(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new ScimSearchOptions
            {
                DefaultPageSize = 2,
                MaximumPageSize = 2,
            },
            cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, target, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        AssertError(text, HttpStatusCode.BadRequest, "invalidCount", InvalidCount);
    }

    [Theory]
    [InlineData("/Users?count=x", "invalidCount", InvalidCount)]
    [InlineData("/Users?cursor=&count=x", "invalidCount", InvalidCount)]
    [InlineData("/Users?startIndex=1&count=x", null, "Expected an integer search value.")]
    [InlineData("/Users?startIndex=1&count=1.5", null, "Expected an integer search value.")]
    public async Task GetUsers_NonIntegerCount_NamesTheCursorOnlyForACursorRequest(
        string target,
        string? scimType,
        string detail
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(null, cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, target, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        AssertError(text, HttpStatusCode.BadRequest, scimType, detail);
    }

    private static async Task<ScimProviderTestHost> StartAsync(
        ScimSearchOptions? options,
        CancellationToken cancellationToken,
        Action<ScimProviderTestPolicy>? configure = null,
        ScimServiceCapabilities? capabilities = null,
        Action<IServiceCollection>? services = null
    )
    {
        var policy = new ScimProviderTestPolicy
        {
            Capabilities = capabilities ?? new ScimServiceCapabilities([s_bearer]),
            ConfigureServices = services,
            Connection = caller => (ScimProviderTestPolicy.TenantId, ScimProviderTestPolicy.SourceId,
                caller.Identity?.Name ?? "client"),
        };

        if (options is not null)
        {
            policy.SearchGrant = new ScimSearchGrant(null, "cursor-pagination", options);
        }

        configure?.Invoke(policy);
        var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        await host.CreateUserAsync("alice", cancellationToken);
        await host.CreateUserAsync("bob", cancellationToken);
        await host.CreateUserAsync("carol", cancellationToken);

        return host;
    }

    private static void AssertError(
        string text,
        HttpStatusCode status,
        string? scimType,
        string detail
    )
    {
        using var error = JsonDocument.Parse(text);
        Assert.Equal(
            ScimProviderTestHost.ErrorSchema,
            Assert
                .Single(
                    error
                        .RootElement
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal(((int)status).ToString(CultureInfo.InvariantCulture), Text(error.RootElement, "status"));
        Assert.Equal(
            scimType,
            error.RootElement.TryGetProperty("scimType", out var type)
                ? type.GetString()
                : null);

        Assert.Equal(detail, Text(error.RootElement, "detail"));
        foreach (var member in new[] { "Resources", "totalResults", "nextCursor", "previousCursor" })
        {
            Assert.False(error.RootElement.TryGetProperty(member, out _));
        }
    }

    private static string[] UserNames(
        JsonElement page
    ) => page
        .GetProperty("Resources")
        .EnumerateArray()
        .Select(resource => Text(resource, "userName"))

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static string Text(
        JsonElement element,
        string name
    ) => Assert.IsType<string>(
        element
            .GetProperty(name)
            .GetString(),
        exactMatch: false);

    private static int Integer(
        JsonElement element,
        string name
    ) => element
        .GetProperty(name)
        .GetInt32();
}
