using Doka.AspNetCore.Scim.Async;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

/// <summary>
///     The result routes mapped on their own answer an unknown result while the host runs no asynchronous execution.
/// </summary>
public sealed class ScimAsyncResultsWithoutAuthorityTests
{
    private const string Result = "/AsyncResults/0123456789abcdef0123456789abcdef";

    public static TheoryData<bool, string> Hosts => new()
    {
        { true, "GET" },
        { true, "HEAD" },
        { false, "GET" },
        { false, "HEAD" },
    };

    [Theory]
    [MemberData(nameof(Hosts))]
    public async Task Request_AuthenticatedAndNoAsyncAuthority_Returns404(
        bool providerServices,
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var app = Build(providerServices);
        await using var running = await app.StartUntilDisposedAsync(cancellationToken);
        using var client = Client(app);
        using var request = new HttpRequestMessage(new HttpMethod(method), new Uri(Result, UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "reader");

        // Act
        using var response = await client.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Delete_AuthenticatedAndNoAsyncAuthority_Returns404BeforeTheMethodCheck(
        bool providerServices
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var app = Build(providerServices);
        await using var running = await app.StartUntilDisposedAsync(cancellationToken);
        using var client = Client(app);
        using var request = new HttpRequestMessage(HttpMethod.Delete, new Uri(Result, UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "reader");

        // Act
        using var response = await client.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(Hosts))]
    public async Task Request_AnonymousAndNoAsyncAuthority_IsChallenged(
        bool providerServices,
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var app = Build(providerServices);
        await using var running = await app.StartUntilDisposedAsync(cancellationToken);
        using var client = Client(app);
        using var request = new HttpRequestMessage(new HttpMethod(method), new Uri(Result, UriKind.Relative));

        // Act
        using var response = await client.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static WebApplication Build(
        bool providerServices
    )
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScimTestBudget();
        builder.Logging.ClearProviders();
        builder
            .Services
            .AddScimTestTransport()
            .AddAuthentication("test")
            .AddScheme<AuthenticationSchemeOptions, ScimTestBearerAuthentication>("test", _ => { });

        if (providerServices)
        {
            builder.Services.AddScimProvider();
        }

        builder
            .WebHost
            .UseKestrel()
            .UseUrls("http://127.0.0.1:0");

        var app = builder.Build();
        app.UseAuthentication();
        app.MapScimAsyncResults();

        return app;
    }

    // WHY: The client serves exactly the one host the test started and is disposed together with it.
    // ReSharper disable once ShortLivedHttpClient
    private static HttpClient Client(
        WebApplication app
    ) => new() { BaseAddress = new Uri(app.Urls.Single()) };
}
