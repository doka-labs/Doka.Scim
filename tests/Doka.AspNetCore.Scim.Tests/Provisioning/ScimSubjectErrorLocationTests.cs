using System.Net.Http.Headers;
using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

// WHY: The provider authorizes a subject alias request once before admission and once under its permit. Each test
// fails the second authorization, after the binding was resolved, the way an exhausted host or a failing store does.
public sealed class ScimSubjectErrorLocationTests
{
    private const int AuthorizationUnderThePermit = 2;

    [Fact]
    public async Task GetMe_HostAnswers429ForTheBoundSubject_Returns429AtThePermanentLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (host, policy, expected) = await StartBoundAsync(cancellationToken);
        await using var owned = host;
        FailSecondAuthorization(
            policy,
            () => new ScimProtocolException(ScimHttpStatusCodes.TooManyRequests, null, "Too many requests."));

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, "/Me", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal(expected, response.Headers.Location);
    }

    [Fact]
    public async Task GetMe_ServerFailsForTheBoundSubject_Returns500AtThePermanentLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (host, policy, expected) = await StartBoundAsync(cancellationToken);
        await using var owned = host;
        FailSecondAuthorization(policy, () => new InvalidOperationException("The host failed."));

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, "/Me", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(expected, response.Headers.Location);
        var error = await response.ReadJsonAsync(cancellationToken);
        Assert.Equal(
            "500",
            error
                .GetProperty("status")
                .GetString());
    }

    [Fact]
    public async Task PutMe_EarlyInputErrorForTheBoundSubject_Returns400AtThePermanentLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (host, _, expected) = await StartBoundAsync(cancellationToken);
        await using var owned = host;
        using var request = new HttpRequestMessage(
            HttpMethod.Put,
            new Uri(ScimProviderTestHost.BasePath + "/Me", UriKind.Relative));

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "client");
        request.Content = new StringContent(
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"subject"}""",
            Encoding.UTF8,
            "application/scim+json");

        request.Content.Headers.ContentRange = new ContentRangeHeaderValue(0, 10, 100);

        // Act
        using var response = await host.Client.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(expected, response.Headers.Location);
    }

    [Fact]
    public async Task GetMe_SubjectWithoutResource_Returns404WithoutLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (host, _, _) = await StartBoundAsync(cancellationToken, bound: false);
        await using var owned = host;

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, "/Me", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    private static void FailSecondAuthorization(
        ScimProviderTestPolicy policy,
        Func<Exception> failure
    )
    {
        var authorizations = 0;
        policy.BeforeResolve = (_, _) => Interlocked.Increment(ref authorizations) == AuthorizationUnderThePermit
            ? Task.FromException(failure())
            : Task.CompletedTask;
    }

    private static async Task<(ScimProviderTestHost Host, ScimProviderTestPolicy Policy, Uri Expected)> StartBoundAsync(
        CancellationToken cancellationToken,
        bool bound = true
    )
    {
        var subject = new Subject();
        var policy = new ScimProviderTestPolicy
        {
            ConfigureServices = services => services.AddSingleton<IScimMeResolver>(subject),
        };

        var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = (await host.CreateUserAsync("subject", cancellationToken))
            .GetProperty("id")
            .GetString();

        subject.ResourceId = bound
            ? id
            : null;

        return (host, policy, new Uri(ScimProviderTestPolicy.ServiceBase.AbsoluteUri + "/Users/" + id));
    }

    private sealed class Subject : IScimMeResolver
    {
        internal string? ResourceId { get; set; }

        public ValueTask<ScimMeBinding?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimProvisioningOperation operation,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimMeBinding?>(
            new ScimMeBinding(
                ScimProviderTestPolicy.TenantId,
                ScimProviderTestPolicy.SourceId,
                ScimIdentityResourceTypes.User,
                ResourceId));
    }
}
