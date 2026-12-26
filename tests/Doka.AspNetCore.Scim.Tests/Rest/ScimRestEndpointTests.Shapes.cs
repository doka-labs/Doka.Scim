namespace Doka.AspNetCore.Scim.Tests.Rest;

public sealed partial class ScimRestEndpointTests
{
    [Theory]
    [InlineData("""{"login":"changed","unmapped":"x"}""")]
    [InlineData("""{"login":"changed","aliases":["Ali","Second"]}""")]
    [InlineData("""{"login":"changed","aliases":{"0":"Ali"}}""")]
    public async Task Patch_ValueTheRecordHasNoFieldFor_Returns422ProblemAndChangesNothing(
        string body
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, channel: FormatChannel);
        var id = await host.CreateScimUserAsync("alice", cancellationToken, Person);

        // Act
        var answer = await host.SendAsync(HttpMethod.Patch, "/users/P-1", cancellationToken, body);

        // Assert
        Assert.Equal(HttpStatusCode.UnprocessableContent, answer.Status);
        Assert.Equal("application/problem+json", answer.MediaType);
        Assert.Equal(
            "The body carries a value the record has no field for.",
            answer
                .Body
                .GetProperty("detail")
                .GetString());

        var user = await host.ReadScimAsync("/Users/" + id, cancellationToken);
        Assert.Equal(
            "alice",
            user
                .GetProperty("userName")
                .GetString());
    }

    [Theory]
    [InlineData("""{"login":"changed","person":{"bogus":"x"}}""")]
    [InlineData("""{"login":"changed","mails":[{"value":"b@example.test","bogus":"x"}]}""")]
    [InlineData("""{"login":{"first":"changed"}}""")]
    public async Task Patch_ValueTheMappedFieldCannotTake_Returns422ProblemAndChangesNothing(
        string body
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, channel: FormatChannel);
        var id = await host.CreateScimUserAsync("alice", cancellationToken, Person);

        // Act
        var answer = await host.SendAsync(HttpMethod.Patch, "/users/P-1", cancellationToken, body);

        // Assert
        Assert.Equal(HttpStatusCode.UnprocessableContent, answer.Status);
        Assert.Equal("application/problem+json", answer.MediaType);
        var user = await host.ReadScimAsync("/Users/" + id, cancellationToken);
        Assert.Equal(
            "alice",
            user
                .GetProperty("userName")
                .GetString());

        Assert.False(
            user
                .GetProperty("name")
                .TryGetProperty("bogus", out _));
    }

    [Fact]
    public async Task Put_ValueTheRecordHasNoFieldFor_Returns422ProblemAndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, channel: FormatChannel);
        var id = await host.CreateScimUserAsync("alice", cancellationToken, Person);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Put,
            "/users/P-1",
            cancellationToken,
            """{"number":"P-1","login":"changed","unmapped":"x"}""");

        // Assert
        Assert.Equal(HttpStatusCode.UnprocessableContent, answer.Status);
        Assert.Equal("application/problem+json", answer.MediaType);
        var user = await host.ReadScimAsync("/Users/" + id, cancellationToken);
        Assert.Equal(
            "alice",
            user
                .GetProperty("userName")
                .GetString());
    }

    [Fact]
    public async Task Put_KeyOfNoUserWithAValueTheRecordHasNoFieldFor_Returns422ProblemAndCreatesNothing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Put,
            "/users/P-7",
            cancellationToken,
            """{"login":"grace","unmapped":"x"}""");

        // Assert
        Assert.Equal(HttpStatusCode.UnprocessableContent, answer.Status);
        Assert.Equal("application/problem+json", answer.MediaType);
        Assert.Equal(0, await host.CountScimUsersAsync(cancellationToken));
    }

    [Theory]
    [InlineData("PUT", false, """{"login":"grace","name":"text"}""")]
    [InlineData("POST", false, """{"login":"grace","name":"text"}""")]
    [InlineData("PUT", true, """{"number":"P-7","login":"grace","person":{"bogus":"x"}}""")]
    [InlineData("POST", true, """{"number":"P-7","login":"grace","person":{"bogus":"x"}}""")]
    [InlineData("PUT", true, """{"number":"P-7","login":"grace","mails":[{"value":"g@x.test","bogus":"x"}]}""")]
    [InlineData("POST", true, """{"number":"P-7","login":"grace","mails":[{"value":"g@x.test","bogus":"x"}]}""")]
    public async Task Create_ValueTheRecordCannotHold_Returns422ProblemAndCreatesNothing(
        string method,
        bool formatChannel,
        string body
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(
            cancellationToken,
            channel: formatChannel
                ? FormatChannel
                : null);

        // Act
        var answer = await host.SendAsync(
            new HttpMethod(method),
            "/users/P-7",
            cancellationToken,
            body,
            idempotencyKey: method == "POST"
                ? "\"k-1\""
                : null);

        // Assert
        Assert.Equal(HttpStatusCode.UnprocessableContent, answer.Status);
        Assert.Equal(
            "The body carries a value the record has no field for.",
            answer
                .Body
                .GetProperty("detail")
                .GetString());

        Assert.Equal(0, await host.CountScimUsersAsync(cancellationToken));
    }

    [Fact]
    public async Task Patch_ObjectForANestedFieldTheRecordLacks_AddsItsMembers()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.SendAsync(HttpMethod.Put, "/users/P-7", cancellationToken, """{"login":"grace"}""");

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Patch,
            "/users/P-7",
            cancellationToken,
            """{"name":{"first":"Grace"}}""");

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Equal(
            "Grace",
            answer
                .Body
                .GetProperty("name")
                .GetProperty("first")
                .GetString());
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    public async Task Create_RecordWithARepeatedMember_Returns422AndCreatesNothing(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);

        // Act
        var answer = await host.SendAsync(
            new HttpMethod(method),
            "/users/P-9",
            cancellationToken,
            """{"login":"grace","login":"mallory"}""",
            null,
            "\"k-1\"");

        // Assert
        Assert.Equal((HttpStatusCode.UnprocessableContent, "invalid-row"), (answer.Status, Text(answer.Body, "code")));

        Assert.Equal(0, await host.CountScimUsersAsync(cancellationToken));
    }

    [Fact]
    public async Task Patch_RepeatedMember_Returns422AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        var before = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Patch,
            "/users/P-1",
            cancellationToken,
            """{"display":"First","display":"Second"}""");

        // Assert
        Assert.Equal((HttpStatusCode.UnprocessableContent, "invalid-row"), (answer.Status, Text(answer.Body, "code")));

        var after = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);
        Assert.Equal(before.Text, after.Text);
    }
}
