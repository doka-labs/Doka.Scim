using System.Reflection;
using Doka.AspNetCore.Scim.Hosting;
using Microsoft.AspNetCore.Routing;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimHostAuthenticationTests
{
    private const string CreatedPasswordText = "Created-5b9e-horse-battery-17";

    private const string PasswordUserBody = $$"""{"schemas":"""
        + $$"""["urn:ietf:params:scim:schemas:core:2.0:"""
        + $$"""User"],"userName":"alice","password":"{{CreatedPasswordText}}"}""";

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string> EntryPoints => new(ScimEntryPoints.All.Keys);

    [Theory]
    [InlineData(nameof(ScimTestAuthentication.None))]
    [InlineData(nameof(ScimTestAuthentication.ServicesWithoutScheme))]
    [InlineData(nameof(ScimTestAuthentication.TwoSchemesWithoutDefault))]
    public async Task MapScimProvider_HostCannotChallengeCallers_ThrowsMissingPrerequisite(
        string authentication
    )
    {
        // Arrange
        var policy = new ScimProviderTestPolicy { Authentication = Enum.Parse<ScimTestAuthentication>(authentication) };

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            await using var host = await ScimProviderTestHost.StartAsync(policy, TestContext.Current.CancellationToken);
        });

        // Assert
        var diagnostic = Assert.IsType<ScimFeatureDiagnostic>(
            Assert
                .IsType<InvalidOperationException>(error)
                .Data[typeof(ScimFeatureDiagnostic)]);

        Assert.Equal("provider", diagnostic.Feature);
        Assert.Equal(ScimFeatureState.MissingPrerequisite, diagnostic.State);
        Assert.Contains("authentication", diagnostic.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(diagnostic.Remedy);
    }

    [Theory]
    [InlineData(nameof(ScimTestAuthentication.RedirectingCookie))]
    [InlineData(nameof(ScimTestAuthentication.ChallengeWithoutHeader))]
    public async Task MapScimProvider_ChallengeWithoutStatus401AndWwwAuthenticate_ThrowsMissingPrerequisite(
        string authentication
    )
    {
        // Arrange
        var policy = new ScimProviderTestPolicy { Authentication = Enum.Parse<ScimTestAuthentication>(authentication) };

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            await using var host = await ScimProviderTestHost.StartAsync(policy, TestContext.Current.CancellationToken);
        });

        // Assert
        var diagnostic = Assert.IsType<ScimFeatureDiagnostic>(
            Assert
                .IsType<InvalidOperationException>(error)
                .Data[typeof(ScimFeatureDiagnostic)]);

        Assert.Equal(ScimFeatureState.MissingPrerequisite, diagnostic.State);
        Assert.Contains("WWW-Authenticate", diagnostic.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetUsers_AnonymousCallerOfHostWithAnHttpChallenge_Returns401WithWwwAuthenticate()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, "/Users", cancellationToken, authenticated: false);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(
            "Bearer",
            Assert.Single(response.Headers.WwwAuthenticate)
                .Scheme);
    }

    [Theory]
    [InlineData(nameof(ScimTestAuthentication.Scheme))]
    [InlineData(nameof(ScimTestAuthentication.SchemeWithoutDefault))]
    [InlineData(nameof(ScimTestAuthentication.SchemeWithoutMiddleware))]
    public async Task GetUsers_AnonymousCallerOfHostThatCanChallenge_Returns401WithScimError(
        string authentication
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { Authentication = Enum.Parse<ScimTestAuthentication>(authentication) };
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, "/Users", cancellationToken, authenticated: false);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/scim+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData(nameof(ScimTestAuthentication.Scheme))]
    [InlineData(nameof(ScimTestAuthentication.SchemeWithoutDefault))]
    [InlineData(nameof(ScimTestAuthentication.SchemeWithoutMiddleware))]
    public async Task GetUsers_AuthenticatedCallerOfHostThatCanChallenge_Returns200(
        string authentication
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { Authentication = Enum.Parse<ScimTestAuthentication>(authentication) };
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, "/Users", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task GetUsers_HostServiceWithOnlyAsynchronousDisposal_StartsAndReturns200()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            ConfigureServices = services
                => services.AddScoped<IAuthenticationHandlerProvider, AsynchronouslyDisposedHandlers>(),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, "/Users", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task PostUser_UserWithAPassword_Returns201WithoutASessionForTheCreatedUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Post, "/Users", cancellationToken, PasswordUserBody);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        Assert.False(response.Headers.Contains("WWW-Authenticate"));
        Assert.DoesNotContain(CreatedPasswordText, body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetUsers_AnonymousCallerAfterTheCreationOfAUserWithAPassword_Returns401WithScimError()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        using (var created = await host.SendAsync(HttpMethod.Post, "/Users", cancellationToken, PasswordUserBody))
        {
            RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        }

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, "/Users", cancellationToken, authenticated: false);
        using var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(
            "401",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
        Assert.Equal(
            "Authentication required.",
            error
                .RootElement
                .GetProperty("detail")
                .GetString());

        Assert.DoesNotContain("alice", error.RootElement.GetRawText(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/Users", false)]
    [InlineData("/Bulk", true)]
    public async Task PostCreation_AnonymousCaller_Returns401WithScimErrorAndCreatesNoUser(
        string target,
        bool bulk
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        const string user = """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"anonymous"}""";
        var body = bulk
            ? $$"""{"schemas":["{{ScimTestExchange.BulkSchema}}"],"Operations":["""
            + $$"""{"method":"POST","path":"/Users","bulkId":"one","data":{{user}}}]}"""
            : user;

        // Act
        using var response = await host.SendAsync(HttpMethod.Post, target, cancellationToken, body, false);
        var error = await response.ReadJsonAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        ScimTestExchange.AssertError(error, "401", null, "Authentication required.");
        Assert.Equal(0, await host.CountAsync<ScimUser>(cancellationToken));
    }

    [Fact]
    public async Task PostBulk_AnonymousCaller_Returns401WithoutAllowedMethods()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        const string body = $$"""{"schemas":["{{ScimTestExchange.BulkSchema}}"],"Operations":["""
            + """{"method":"POST","path":"/Users","bulkId":"one","data":{"schemas":"""
            + """["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"anonymous"}}]}""";

        // Act
        using var response = await host.SendAsync(HttpMethod.Post, "/Bulk", cancellationToken, body, false);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(response.Content.Headers.Allow);
    }

    [Fact]
    public async Task PostBulk_AnonymousCaller_Returns401WithNoStore()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        const string body = $$"""{"schemas":["{{ScimTestExchange.BulkSchema}}"],"Operations":[]}""";

        // Act
        using var response = await host.SendAsync(HttpMethod.Post, "/Bulk", cancellationToken, body, false);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    [Theory]
    [InlineData("/Users", false)]
    [InlineData("/Bulk", true)]
    public async Task PostCreation_AuthenticatedCaller_CreatesTheUser(
        string target,
        bool bulk
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        const string user = """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"known"}""";
        var body = bulk
            ? $$"""{"schemas":["{{ScimTestExchange.BulkSchema}}"],"Operations":["""
            + $$"""{"method":"POST","path":"/Users","bulkId":"one","data":{{user}}}]}"""
            : user;

        // Act
        using var response = await host.SendAsync(HttpMethod.Post, target, cancellationToken, body);

        // Assert
        Assert.True(response.IsSuccessStatusCode, $"{target} returned {(int)response.StatusCode}.");
        Assert.Equal(1, await host.CountAsync<ScimUser>(cancellationToken));
    }

    [Theory]
    [MemberData(nameof(EntryPoints))]
    public async Task Map_HostWithoutAuthentication_ThrowsMissingPrerequisiteNamingTheEntryPoint(
        string entryPoint
    )
    {
        // Arrange
        await using var app = WebApplication
            .CreateBuilder()
            .Build();

        var map = ScimEntryPoints.All[entryPoint];

        // Act
        var error = Map(map, app);

        // Assert
        var diagnostic = Assert.IsType<ScimFeatureDiagnostic>(
            Assert
                .IsType<InvalidOperationException>(error)
                .Data[typeof(ScimFeatureDiagnostic)]);

        Assert.Equal(ScimFeatureState.MissingPrerequisite, diagnostic.State);
        Assert.StartsWith(entryPoint + " requires the host's authentication services.", diagnostic.Reason);
    }

    private static Exception? Map(
        Action<IEndpointRouteBuilder> map,
        IEndpointRouteBuilder routes
    ) => Record.Exception(() => map(routes));

    [Fact]
    public void EntryPoints_PublicMapMethodsOfTheAssembly_AreAllCovered()
    {
        // Arrange
        var covered = ScimEntryPoints.All.Keys.Order(StringComparer.Ordinal);

        // Act
        var declared = typeof(ScimProviderExtensions)
            .Assembly
            .GetExportedTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(method => method.GetParameters() is [{ ParameterType: var first }, ..]
                && first == typeof(IEndpointRouteBuilder))
            .Select(method => method.Name)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);

        // Assert
        Assert.Equal(declared, covered);
    }

    /// <summary>Throws when an arranged step did not end with the expected outcome.</summary>
    private static void RequireOutcome<T>(
        T expected,
        T actual
    )
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException(
                "The arranged step ended with " + actual + " instead of " + expected + ".");
        }
    }

    /// <summary>Resolves the handlers of the host and can be disposed only asynchronously.</summary>
    private sealed class AsynchronouslyDisposedHandlers : IAuthenticationHandlerProvider, IAsyncDisposable
    {
        private readonly AuthenticationHandlerProvider _handlers;

        public AsynchronouslyDisposedHandlers(
            IAuthenticationSchemeProvider schemes
        )
        {
            _handlers = new AuthenticationHandlerProvider(schemes);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public Task<IAuthenticationHandler?> GetHandlerAsync(
            HttpContext context,
            string authenticationScheme
        ) => _handlers.GetHandlerAsync(context, authenticationScheme);
    }
}
