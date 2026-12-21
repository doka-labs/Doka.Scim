using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Rest;

public sealed partial class ScimRestEndpointTests
{
    private const string LastModifiedField = "Last-Modified";
    private const string BeforeTheChange = "Fri, 01 Jan 2049 00:00:00 GMT";

    private static readonly DateTimeOffset s_changed = new(
        2050,
        1,
        1,
        0,
        0,
        0,
        TimeSpan.Zero);

    private static readonly DateTimeOffset s_past = new(
        2020,
        1,
        1,
        0,
        0,
        0,
        TimeSpan.Zero);

    [Fact]
    public async Task Get_UserWithAModificationTime_ReturnsItAsLastModified()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, Dated(s_past));
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);
        var head = await host.SendAsync(HttpMethod.Head, "/users/P-1", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Equal("Wed, 01 Jan 2020 00:00:00 GMT", answer.Headers[LastModifiedField]);
        Assert.Equal(answer.Headers[LastModifiedField], head.Headers[LastModifiedField]);
    }

    [Fact]
    public async Task Get_ModificationTimeAfterTheClock_ReturnsLastModifiedNotAfterTheDate()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, Dated(s_changed));
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);

        // Assert
        var modified = DateTimeOffset.Parse(answer.Headers[LastModifiedField], CultureInfo.InvariantCulture);
        var date = DateTimeOffset.Parse(answer.Headers["Date"], CultureInfo.InvariantCulture);
        Assert.True(modified <= date);
        Assert.True(modified < s_changed);
    }

    [Fact]
    public async Task Get_ModificationTimeChangedBetweenTwoReads_ReturnsTheTimeOfEachRead()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var modified = new[] { s_past };
        var policy = new ScimProviderTestPolicy { RepresentationLastModified = (_, _) => modified[0] };
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        var first = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);
        modified[0] = s_past.AddDays(1);

        // Act
        var second = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);

        // Assert
        Assert.Equal("Wed, 01 Jan 2020 00:00:00 GMT", first.Headers[LastModifiedField]);
        Assert.Equal("Thu, 02 Jan 2020 00:00:00 GMT", second.Headers[LastModifiedField]);
    }

    [Fact]
    public async Task Get_GroupRecord_ReturnsAnEntityTagButNoLastModified()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, Dated(s_past));
        await CreateTeamOfBobAsync(host, cancellationToken);

        // Act
        var answer = await host.SendAsync(HttpMethod.Get, "/groups/G-1", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.NotNull(answer.EntityTag);
        Assert.False(answer.Headers.ContainsKey(LastModifiedField));
    }

    [Fact]
    public async Task Put_UserWithAModificationTime_AnswersWithoutAValidator()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, Dated(s_past));
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(HttpMethod.Put, "/users/P-1", cancellationToken, ReplacedAlice);

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Null(answer.EntityTag);
        Assert.False(answer.Headers.ContainsKey(LastModifiedField));
    }

    [Fact]
    public async Task Patch_UserWithAModificationTime_AnswersWithLastModified()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, Dated(s_past));
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(HttpMethod.Patch, "/users/P-1", cancellationToken, Rename);

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Equal("Wed, 01 Jan 2020 00:00:00 GMT", answer.Headers[LastModifiedField]);
    }

    [Fact]
    public async Task Post_Retry_ReplaysTheLastModifiedOfTheCreatedUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, Dated(s_past));
        var first = await host.SendAsync(HttpMethod.Post, "/users/P-9", cancellationToken, Grace, null, "\"k-1\"");

        // Act
        var retry = await host.SendAsync(HttpMethod.Post, "/users/P-9", cancellationToken, Grace, null, "\"k-1\"");

        // Assert
        Assert.Equal(HttpStatusCode.Created, retry.Status);
        Assert.Equal("Wed, 01 Jan 2020 00:00:00 GMT", first.Headers[LastModifiedField]);
        Assert.Equal(first.Headers[LastModifiedField], retry.Headers[LastModifiedField]);
    }

    [Fact]
    public async Task Get_IfNoneMatchWithTheCurrentTag_Returns304WithTheValidatorAndCacheFieldsOnly()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, Dated(s_past));
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        var current = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Get,
            "/users/P-1",
            cancellationToken,
            ifNoneMatch: current.EntityTag);

        // Assert
        Assert.Equal(HttpStatusCode.NotModified, answer.Status);
        Assert.Equal(current.EntityTag, answer.EntityTag);
        Assert.Equal(current.Headers["Cache-Control"], answer.Headers["Cache-Control"]);
        Assert.True(answer.Headers.ContainsKey("Date"));
        Assert.True(current.Headers.ContainsKey(LastModifiedField));
        Assert.False(answer.Headers.ContainsKey(LastModifiedField));
        Assert.Null(answer.MediaType);
        Assert.Empty(answer.Text);
    }

    [Fact]
    public async Task Get_IfModifiedSinceBeforeTheChange_ReturnsTheRecord()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, Dated(s_changed));
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Get,
            "/users/P-1",
            cancellationToken,
            headers: new Dictionary<string, string> { ["If-Modified-Since"] = BeforeTheChange });

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.NotEmpty(answer.Text);
    }

    [Theory]
    [InlineData("not a date")]
    [InlineData(AfterTheChange + ", " + AfterTheChange)]
    public async Task Get_IfModifiedSinceThatIsNoSingleDate_IgnoresIt(
        string field
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, Dated(s_changed));
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Get,
            "/users/P-1",
            cancellationToken,
            headers: new Dictionary<string, string> { ["If-Modified-Since"] = field });

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
    }

    [Fact]
    public async Task Get_IfModifiedSinceWithoutAModificationTime_IgnoresIt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Get,
            "/users/P-1",
            cancellationToken,
            headers: new Dictionary<string, string> { ["If-Modified-Since"] = AfterTheChange });

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.False(answer.Headers.ContainsKey(LastModifiedField));
    }

    [Fact]
    public async Task Get_IfNoneMatchOfAnotherTagAndIfModifiedSinceAfterTheChange_IgnoresTheDate()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, Dated(s_changed));
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Get,
            "/users/P-1",
            cancellationToken,
            ifNoneMatch: "\"other\"",
            headers: new Dictionary<string, string> { ["If-Modified-Since"] = AfterTheChange });

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.NotEmpty(answer.Text);
    }

    [Fact]
    public async Task Patch_IfUnmodifiedSinceBeforeTheChange_Returns412AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, Dated(s_changed));
        var id = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Patch,
            "/users/P-1",
            cancellationToken,
            Rename,
            headers: new Dictionary<string, string> { ["If-Unmodified-Since"] = BeforeTheChange });

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, answer.Status);
        Assert.Equal(
            "Alice",
            (await host.ReadScimAsync("/Users/" + id, cancellationToken))
            .GetProperty("displayName")
            .GetString());
    }

    [Fact]
    public async Task Patch_IfUnmodifiedSinceAfterTheChange_ChangesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, Dated(s_changed));
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Patch,
            "/users/P-1",
            cancellationToken,
            Rename,
            headers: new Dictionary<string, string> { ["If-Unmodified-Since"] = AfterTheChange });

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Equal(
            "Renamed",
            answer
                .Body
                .GetProperty("display")
                .GetString());
    }

    [Fact]
    public async Task Patch_IfMatchOfTheCurrentTagWithIfUnmodifiedSinceBeforeTheChange_IgnoresTheDate()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, Dated(s_changed));
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        var current = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Patch,
            "/users/P-1",
            cancellationToken,
            Rename,
            ifMatch: current.EntityTag,
            headers: new Dictionary<string, string> { ["If-Unmodified-Since"] = BeforeTheChange });

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
    }

    [Theory]
    [InlineData("not a date")]
    [InlineData(BeforeTheChange + ", " + BeforeTheChange)]
    public async Task Patch_IfUnmodifiedSinceThatIsNoSingleDate_IgnoresIt(
        string field
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, Dated(s_changed));
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Patch,
            "/users/P-1",
            cancellationToken,
            Rename,
            headers: new Dictionary<string, string> { ["If-Unmodified-Since"] = field });

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
    }

    [Fact]
    public async Task Patch_GroupWithIfUnmodifiedSinceBeforeTheChange_IgnoresTheDate()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, Dated(s_changed));
        await CreateTeamOfBobAsync(host, cancellationToken);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Patch,
            "/groups/G-1",
            cancellationToken,
            """{"title":"Renamed"}""",
            headers: new Dictionary<string, string> { ["If-Unmodified-Since"] = BeforeTheChange });

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
    }

    private static ScimProviderTestPolicy Dated(
        DateTimeOffset modified
    ) => new() { RepresentationLastModified = (_, _) => modified };
}
