using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string SubjectUser =
        """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"subject"}""";

    private const string SubjectPatch =
        """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
        + """{"op":"replace","path":"displayName","value":"updated"}]}""";

    [Theory]
    [InlineData("PUT", "200")]
    [InlineData("PATCH", "200")]
    [InlineData("DELETE", "204")]
    public async Task SendMe_AsyncWriteOfTheBoundSubject_Returns202WithTheResourceLocation(
        string method,
        string completed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var location = await BindSubjectAsync(redirect: false, cancellationToken);
        _authority.CanRun = false;

        // Act
        using var accepted = await SendAsync(
            new HttpMethod(method),
            "Me",
            new AsyncSend(SubjectBody(method)) { Async = true },
            cancellationToken);

        var body = await accepted.Content.ReadAsByteArrayAsync(cancellationToken);
        var transactions = accepted.Headers.TryGetValues("Set-Txn", out var values)
            ? values.ToArray()
            : [];

        _authority.CanRun = true;
        var result = await ResultAsync("AsyncResults/" + transactions.FirstOrDefault(), cancellationToken);
        var claims = ScimSetCodec.Verify(result, Authority.Issuer, Authority.Audience, _authority.Key);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        Assert.Equal(location, accepted.Headers.Location);
        Assert.Null(accepted.Content.Headers.ContentLocation);
        Assert.Empty(body);
        Assert.Single(transactions);
        Assert.Equal("respond-async", Assert.Single(accepted.Headers.GetValues("Preference-Applied")));
        Assert.Equal(
            completed,
            claims
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse)
                .GetProperty("status")
                .GetString());
    }

    [Theory]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task SendMe_AsyncWriteThroughARedirectingSubject_Returns308WithoutAcceptingTheOperation(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var location = await BindSubjectAsync(redirect: true, cancellationToken);
        using var before = await SendAsync(HttpMethod.Get, location.AbsolutePath.TrimStart('/'), cancellationToken);
        var stored = await before.Content.ReadAsStringAsync(cancellationToken);

        // WHY: The fixture client follows redirects; this test needs one client that reports them instead.
        // ReSharper disable once ShortLivedHttpClient
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        client.Timeout = Timeout.InfiniteTimeSpan;

        client.BaseAddress = Client.BaseAddress;

        // Act
        using var redirected = await SendAsync(
            new HttpMethod(method),
            "Me",
            new AsyncSend(SubjectBody(method))
            {
                Async = true,
                Client = client,
            },
            cancellationToken);

        var body = await redirected.Content.ReadAsByteArrayAsync(cancellationToken);
        using var after = await SendAsync(HttpMethod.Get, location.AbsolutePath.TrimStart('/'), cancellationToken);
        await using var di = App.Services.CreateAsyncScope();
        var db = di.ServiceProvider.GetRequiredService<Host>();
        var operations = await db
            .Set<ScimAsyncOperation>()
            .CountAsync(cancellationToken);

        var journal = await db
            .Set<ScimJournalEntry>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.PermanentRedirect, redirected.StatusCode);
        Assert.Equal(location, redirected.Headers.Location);
        Assert.True(redirected.Headers.CacheControl?.NoStore);
        Assert.Empty(body);
        Assert.False(redirected.Headers.Contains("Set-Txn"));
        Assert.False(redirected.Headers.Contains("Preference-Applied"));
        Assert.Equal(0, operations);
        Assert.Equal(1, journal);
        Assert.Equal(stored, await after.Content.ReadAsStringAsync(cancellationToken));
    }

    [Theory]
    [InlineData(false, "kept")]
    [InlineData(true, null)]
    public async Task PutUser_OmissionRulesReplacedAfterAcceptance_AppliesTheRulesOfTheExecution(
        bool replaced,
        string? expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        const string schema = "urn:ietf:params:scim:schemas:core:2.0:User";
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            $$"""{"schemas":["{{schema}}"],"userName":"subject","displayName":"kept"}""",
            cancellationToken);

        _authority.PutPolicy = new ScimPutPolicy(
            ScimIdentityResourceTypes.User,
            "client-a-v1",
            [new ScimPutRule(schema, "displayName")]);

        _authority.CanRun = false;
        var target = Assert.IsType<Uri>(created.Headers.Location, exactMatch: false)
            .AbsolutePath;

        target = target[(target.IndexOf("/scim/", StringComparison.Ordinal) + 6)..];

        // Act
        using var accepted = await SendAsync(
            HttpMethod.Put,
            target,
            new AsyncSend(SubjectUser) { Async = true },
            cancellationToken);

        if (replaced)
        {
            _authority.PutPolicy = null;
        }

        _authority.CanRun = true;
        await ResultAsync(
            "AsyncResults/"
            + accepted
                .Headers
                .GetValues("Set-Txn")
                .Single(),
            cancellationToken);

        using var current = await SendAsync(HttpMethod.Get, target, cancellationToken);
        using var document = JsonDocument.Parse(await current.Content.ReadAsByteArrayAsync(cancellationToken));

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        Assert.Equal(
            expected,
            document.RootElement.TryGetProperty("displayName", out var name)
                ? name.GetString()
                : null);
    }

    [Fact]
    public async Task PostMe_AsyncCreationOfTheUnboundSubject_Returns202AtTheAddressOfTheCreatedResource()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _authority.AliasSubject = null;
        _authority.AliasKey = "subject-one";
        _authority.CanRun = false;

        // Act
        using var accepted = await SendAsync(
            HttpMethod.Post,
            "Me",
            new AsyncSend(SubjectUser) { Async = true },
            cancellationToken);

        var body = await accepted.Content.ReadAsByteArrayAsync(cancellationToken);
        var transactions = accepted.Headers.TryGetValues("Set-Txn", out var values)
            ? values.ToArray()
            : [];

        _authority.CanRun = true;
        var result = await ResultAsync("AsyncResults/" + transactions.FirstOrDefault(), cancellationToken);
        var claims = ScimSetCodec.Verify(result, Authority.Issuer, Authority.Audience, _authority.Key);
        using var listed = await SendAsync(
            HttpMethod.Get,
            "Users?filter=userName%20eq%20%22subject%22",
            cancellationToken);

        using var users = JsonDocument.Parse(await listed.Content.ReadAsByteArrayAsync(cancellationToken));
        var created = Assert.Single(
            users
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        Assert.Single(transactions);
        Assert.Equal(
            created
                .GetProperty("meta")
                .GetProperty("location")
                .GetString(),
            accepted.Headers.Location?.AbsoluteUri);

        Assert.Empty(body);
        Assert.Equal("respond-async", Assert.Single(accepted.Headers.GetValues("Preference-Applied")));
        Assert.Equal(
            "201",
            claims
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse)
                .GetProperty("status")
                .GetString());
    }

    private async Task<Uri> BindSubjectAsync(
        bool redirect,
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(HttpMethod.Post, "Users", SubjectUser, cancellationToken);
        using var document = JsonDocument.Parse(await created.Content.ReadAsByteArrayAsync(cancellationToken));
        _authority.AliasSubject = document
            .RootElement
            .GetProperty("id")
            .GetString();

        _authority.AliasKey = "subject-one";
        _authority.AliasRedirect = redirect;

        return Assert.IsType<Uri>(created.Headers.Location, exactMatch: false);
    }

    private static string? SubjectBody(
        string method
    ) => method switch
    {
        "PUT" => SubjectUser,
        "PATCH" => SubjectPatch,
        _ => null,
    };
}
