using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

// WHY: The provider authorizes a subject alias request once before admission and once under its permit. Each test
// fails the second authorization, after the binding was resolved, the way an exhausted host or a failing store does.
public sealed class ScimSubjectErrorLocationTests
{
    private const int AuthorizationUnderThePermit = 2;
    private const int LocationOmitted = 4021;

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
        using var request = PartialPut();

        // Act
        using var response = await host.Client.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(expected, response.Headers.Location);
    }

    [Fact]
    public async Task PutMe_LocationCheckUnavailable_KeepsTheInputErrorAndLogsTheOmittedLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (host, policy, _) = await StartBoundAsync(cancellationToken);
        await using var owned = host;
        policy.BeforeResolve = (_, _) => Task.FromException(
            new ScimProtocolException(ScimHttpStatusCodes.ServiceUnavailable, null, "The store is unreachable."));

        using var request = PartialPut();

        // Act
        using var response = await host.Client.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.Contains(
            Assert.IsType<ScimTestLog>(policy.Log)
                .Entries,
            entry => entry is { EventId: LocationOmitted, Level: LogLevel.Warning });
    }

    [Fact]
    public async Task PutMe_LocationCheckRefusesTheCaller_OmitsTheLocationWithoutAWarning()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (host, policy, _) = await StartBoundAsync(cancellationToken);
        await using var owned = host;
        policy.BeforeResolve = (_, _) => Task.FromException(
            new ScimProtocolException(ScimHttpStatusCodes.Forbidden, null, "Not allowed."));

        using var request = PartialPut();

        // Act
        using var response = await host.Client.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.DoesNotContain(
            Assert.IsType<ScimTestLog>(policy.Log)
                .Entries,
            entry => entry.EventId == LocationOmitted);
    }

    [Fact]
    public async Task PatchMe_BodyErrorWhileTheLocationCheckIsUnavailable_KeepsTheErrorAndLogsTheOmittedLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (host, policy, _) = await StartBoundAsync(cancellationToken);
        await using var owned = host;
        FailAuthorization(
            policy,
            AuthorizationUnderThePermit + 1,
            () => new ScimProtocolException(ScimHttpStatusCodes.ServiceUnavailable, null, "The store is unreachable."));

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Patch,
            "/Me",
            cancellationToken,
            """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
            "Operations":[{"op":"replace","path":"nothing","value":"x"}]}
            """);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(
            Assert.IsType<ScimTestLog>(policy.Log)
                .Entries,
            entry => entry is { EventId: LocationOmitted, Level: LogLevel.Warning });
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

    // WHY: The endpoint refuses a partial PUT before the operation begins, so the location needs its own check.
    private static HttpRequestMessage PartialPut()
    {
        var request = new HttpRequestMessage(
            HttpMethod.Put,
            new Uri(ScimProviderTestHost.BasePath + "/Me", UriKind.Relative));

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "client");
        request.Content = new StringContent(
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"subject"}""",
            Encoding.UTF8,
            "application/scim+json");

        request.Content.Headers.ContentRange = new ContentRangeHeaderValue(0, 10, 100);

        return request;
    }

    private static void FailSecondAuthorization(
        ScimProviderTestPolicy policy,
        Func<Exception> failure
    ) => FailAuthorization(policy, AuthorizationUnderThePermit, failure);

    private static void FailAuthorization(
        ScimProviderTestPolicy policy,
        int position,
        Func<Exception> failure
    )
    {
        var authorizations = 0;
        policy.BeforeResolve = (_, _) => Interlocked.Increment(ref authorizations) == position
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
            Log = new ScimTestLog(),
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
