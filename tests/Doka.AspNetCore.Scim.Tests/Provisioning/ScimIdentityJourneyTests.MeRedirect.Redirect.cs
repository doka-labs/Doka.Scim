namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private static readonly string[] s_redirectMethods = ["GET", "HEAD", "PUT", "PATCH", "DELETE"];
    private static readonly string?[] s_redirectRefusedActors = [null, "unknown", "source-b", "tenant-b"];

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string, string?> RedirectRefusals => new(
        s_redirectMethods.SelectMany(method => s_redirectRefusedActors.Select(actor => (method, actor))));

    [Theory]
    [InlineData("GET")]
    [InlineData("HEAD")]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task SendToMe_RedirectingSubjectFromAnUntrustedHost_RedirectsPermanentlyToTheTrustedTarget(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var subject = await RedirectedSubject.CreateAsync(this, method, cancellationToken);

        // Act
        using var redirected = await subject.SendAsync(
            subject.Alias,
            "source-a",
            subject.Validator,
            true,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.PermanentRedirect, redirected.StatusCode);
        Assert.Equal(subject.Destination, redirected.Headers.Location);
        Assert.True(redirected.Headers.CacheControl?.NoStore);
        Assert.Empty(await redirected.Content.ReadAsByteArrayAsync(cancellationToken));
        Assert.Equal(1, await CountJournalEntriesAsync(cancellationToken));
    }

    [Theory]
    [MemberData(nameof(RedirectRefusals))]
    public async Task SendToMe_CallerWithoutTheSubject_RefusesWithoutRedirect(
        string method,
        string? actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var subject = await RedirectedSubject.CreateAsync(this, method, cancellationToken);

        // Act
        using var refused = await subject.SendAsync(subject.Alias, actor, subject.Validator, false, cancellationToken);

        // Assert
        Assert.Equal(
            actor is null
                ? HttpStatusCode.Unauthorized
                : HttpStatusCode.NotFound,
            refused.StatusCode);

        Assert.Null(refused.Headers.Location);
    }

    [Theory]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task WriteRedirectTarget_StaleValidator_Returns412ScimErrorWithoutWriting(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var subject = await RedirectedSubject.CreateAsync(this, method, cancellationToken);

        // Act
        using var stale = await subject.SendAsync(
            subject.Destination,
            "source-a",
            "\"obsolete\"",
            false,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.Equal("application/scim+json", stale.Content.Headers.ContentType?.ToString());
        using var error = await ReadAsync(stale, cancellationToken);
        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:Error",
            Assert
                .Single(
                    error
                        .RootElement
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal(
            "412",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
        Assert.False(
            string.IsNullOrWhiteSpace(
                error
                    .RootElement
                    .GetProperty("detail")
                    .GetString()));

        Assert.Equal(1, await CountJournalEntriesAsync(cancellationToken));
    }

    [Theory]
    [InlineData("GET", HttpStatusCode.OK, 1, "old")]
    [InlineData("HEAD", HttpStatusCode.OK, 1, "old")]
    [InlineData("PUT", HttpStatusCode.OK, 2, "new")]
    [InlineData("PATCH", HttpStatusCode.OK, 2, "new")]
    public async Task SendToRedirectTarget_ReplayedConditionalRequest_AppliesItOnce(
        string method,
        HttpStatusCode status,
        long journal,
        string displayName
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var subject = await RedirectedSubject.CreateAsync(this, method, cancellationToken);

        // Act
        using var repeat = await subject.SendAsync(
            subject.Destination,
            "source-a",
            subject.Validator,
            false,
            cancellationToken);

        // Assert
        Assert.Equal(status, repeat.StatusCode);
        Assert.Equal(journal, await CountJournalEntriesAsync(cancellationToken));
        using var final = await subject.SendAsync(
            HttpMethod.Get,
            subject.Destination,
            "source-a",
            null,
            false,
            cancellationToken);

        using var result = await ReadAsync(final, cancellationToken);
        Assert.Equal(
            displayName,
            result
                .RootElement
                .GetProperty("displayName")
                .GetString());
    }

    [Fact]
    public async Task DeleteRedirectTarget_ReplayedConditionalRequest_RemovesTheUserAndTheAlias()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var subject = await RedirectedSubject.CreateAsync(this, "DELETE", cancellationToken);

        // Act
        using var repeat = await subject.SendAsync(
            subject.Destination,
            "source-a",
            subject.Validator,
            false,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, repeat.StatusCode);
        Assert.Equal(2, await CountJournalEntriesAsync(cancellationToken));
        using var final = await subject.SendAsync(
            HttpMethod.Get,
            subject.Destination,
            "source-a",
            null,
            false,
            cancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, final.StatusCode);
        using var deleted = await subject.SendAsync(
            HttpMethod.Delete,
            subject.Alias,
            "source-a",
            null,
            false,
            cancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, deleted.StatusCode);
        Assert.Null(deleted.Headers.Location);
    }

    // WHY: The subject alias redirects to its trusted target, so the tests need a client that reports redirects
    // instead of following them, the alias with a foreign selection and the validator of the target.
    private sealed class RedirectedSubject : IDisposable
    {
        private const string Selection = "?attributes=id,userName,displayName&source=foreign";

        private const string Input =
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alias-one","displayName":"old"}""";

        private readonly string? _body;

        private readonly HttpClient _client = new(new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };

        private readonly HttpMethod _method;

        private RedirectedSubject(
            string method,
            Uri alias,
            Uri destination
        )
        {
            _method = new HttpMethod(method);
            _body = method switch
            {
                "PUT" => Input.Replace("old", "new", StringComparison.Ordinal),
                "PATCH" => """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
                    + """{"op":"replace","path":"displayName","value":"new"}]}""",
                _ => null,
            };

            Alias = alias;
            Destination = destination;
        }

        internal Uri Alias { get; }
        internal Uri Destination { get; }
        internal string Validator { get; private set; } = "";

        public void Dispose() => _client.Dispose();

        internal static async Task<RedirectedSubject> CreateAsync(
            ScimIdentityJourneyTests journey,
            string method,
            CancellationToken cancellationToken
        )
        {
            var trusted = Assert.IsType<Uri>(journey.Client.BaseAddress, exactMatch: false);
            journey.App.Services.GetRequiredService<Access>()
                .ServiceBase = new Uri(trusted.AbsoluteUri.TrimEnd('/'));

            using var created = await journey.SendAsync(HttpMethod.Post, "Users", "source-a", Input, cancellationToken);
            RequireOutcome(HttpStatusCode.Created, created.StatusCode);
            using var resource = await ReadAsync(created, cancellationToken);
            var binding = journey.App.Services.GetRequiredService<SubjectBinding>();
            binding.Id = resource
                .RootElement
                .GetProperty("id")
                .GetString();

            binding.Redirect = true;
            var subject = new RedirectedSubject(
                method,
                new Uri(trusted, "Me" + Selection),
                new Uri(
                    Assert.IsType<Uri>(created.Headers.Location, exactMatch: false)
                        .AbsoluteUri
                    + Selection));

            using var baseline = await subject.SendAsync(
                HttpMethod.Get,
                subject.Destination,
                "source-a",
                null,
                false,
                cancellationToken);

            subject.Validator = Assert
                .IsType<EntityTagHeaderValue>(baseline.Headers.ETag, exactMatch: false)
                .ToString();

            return subject;
        }

        internal Task<HttpResponseMessage> SendAsync(
            Uri address,
            string? actor,
            string? condition,
            bool forwarded,
            CancellationToken cancellationToken
        ) => SendAsync(_method, address, actor, condition, forwarded, cancellationToken);

        internal async Task<HttpResponseMessage> SendAsync(
            HttpMethod verb,
            Uri address,
            string? actor,
            string? condition,
            bool forwarded,
            CancellationToken cancellationToken
        )
        {
            using var request = new HttpRequestMessage(verb, address);
            if (actor is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", actor);
            }

            if (condition is not null)
            {
                request.Headers.TryAddWithoutValidation("If-Match", condition);
            }

            if (forwarded)
            {
                request.Headers.Host = "untrusted.invalid";
            }

            if (verb == _method
                && _body is not null)
            {
                request.Content = new StringContent(_body, Encoding.UTF8, "application/scim+json");
            }

            return await _client.SendAsync(request, cancellationToken);
        }
    }
}
