using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed class ScimPutAnswerStateTests
{
    private const string Replacement =
        $$"""{"schemas":["{{ScimTestExchange.UserSchema}}"],"userName":"subject","displayName":"Second"}""";

    private const string LaterChange = $$"""{"schemas":["{{ScimTestExchange.PatchSchema}}"],"Operations":["""
        + $$"""{"op":"replace","path":"title","value":"Later"}]}""";

    [Fact]
    public async Task PutUser_ChangeCommittedBeforeTheAnswerIsWritten_AnswersWithItsOwnStateAndVersion()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var commit = new CommitHook();
        var policy = new ScimProviderTestPolicy { Interceptors = [commit] };
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var path = "/Users/" + (await host.CreateUserAsync("subject", cancellationToken)).Id();
        JsonElement? later = null;
        commit.AfterNextCommit = async () =>
        {
            // ReSharper disable once AccessToDisposedClosure
            using var change = await host.ExchangeAsync(HttpMethod.Patch, path, cancellationToken, LaterChange);
            later = await change.ReadJsonAsync(cancellationToken);
        };

        // Act
        using var response = await host.ExchangeAsync(HttpMethod.Put, path, cancellationToken, Replacement);
        var answer = await response.ReadJsonAsync(cancellationToken);
        using var following = await host.ExchangeAsync(HttpMethod.Get, path, cancellationToken);
        var read = await following.ReadJsonAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(later);
        Assert.Equal("Second", Text(later.Value, "displayName"));
        Assert.Equal("Second", Text(answer, "displayName"));
        Assert.Null(Text(answer, "title"));
        Assert.Equal("Later", Text(read, "title"));
        Assert.NotEqual(read.Version(), answer.Version());
        Assert.Equal(later.Value.Version(), read.Version());
        Assert.Equal(following.Headers.ETag?.ToString(), read.Version());
    }

    [Fact]
    public async Task GetUser_ChangeAfterThePutAnswer_ReturnsTheLaterStateUnderItsOwnVersion()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var path = "/Users/" + (await host.CreateUserAsync("subject", cancellationToken)).Id();
        var answer = await host.ReadAsync(HttpMethod.Put, path, HttpStatusCode.OK, cancellationToken, Replacement);
        var later = await host.ReadAsync(HttpMethod.Patch, path, HttpStatusCode.OK, cancellationToken, LaterChange);

        // Act
        using var following = await host.ExchangeAsync(HttpMethod.Get, path, cancellationToken);
        var read = await following.ReadJsonAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, following.StatusCode);
        Assert.Null(Text(answer, "title"));
        Assert.Equal("Later", Text(read, "title"));
        Assert.Equal(later.Version(), following.Headers.ETag?.ToString());
        Assert.NotEqual(answer.Version(), following.Headers.ETag?.ToString());
    }

    [Theory]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task Write_IfMatchWithTheVersionOfASupersededPutAnswer_Returns412WithoutEffect(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var path = "/Users/" + (await host.CreateUserAsync("subject", cancellationToken)).Id();
        var answer = await host.ReadAsync(HttpMethod.Put, path, HttpStatusCode.OK, cancellationToken, Replacement);
        await host.ReadAsync(HttpMethod.Patch, path, HttpStatusCode.OK, cancellationToken, LaterChange);
        var before = await host.ReadAsync(HttpMethod.Get, path, HttpStatusCode.OK, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Act
        using var response = await host.ExchangeAsync(
            new HttpMethod(method),
            path,
            cancellationToken,
            Body(method),
            ifMatch: answer.Version());

        var error = await response.ReadJsonAsync(cancellationToken);
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, path, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        ScimTestExchange.AssertError(error, "412", null, "A request precondition was not met.");
        Assert.Equal(before.GetRawText(), after.GetRawText());
        Assert.Equal(journal, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    [Theory]
    [InlineData("PUT", HttpStatusCode.OK)]
    [InlineData("PATCH", HttpStatusCode.OK)]
    [InlineData("DELETE", HttpStatusCode.NoContent)]
    public async Task Write_IfMatchWithTheVersionOfTheLatestPutAnswer_Succeeds(
        string method,
        HttpStatusCode expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var path = "/Users/" + (await host.CreateUserAsync("subject", cancellationToken)).Id();
        var answer = await host.ReadAsync(HttpMethod.Put, path, HttpStatusCode.OK, cancellationToken, Replacement);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Act
        using var response = await host.ExchangeAsync(
            new HttpMethod(method),
            path,
            cancellationToken,
            Body(method),
            ifMatch: answer.Version());

        // Assert
        Assert.Equal(expected, response.StatusCode);
        Assert.Equal(journal + 1, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    private static string? Body(
        string method
    ) => method switch
    {
        "PUT" => Replacement.Replace("Second", "Third", StringComparison.Ordinal),
        "PATCH" => LaterChange.Replace("Later", "Latest", StringComparison.Ordinal),
        _ => null,
    };

    private static string? Text(
        JsonElement resource,
        string member
    ) => resource.TryGetProperty(member, out var value)
        ? value.GetString()
        : null;

    /// <summary>Runs one action after the next committed transaction, before its request goes on.</summary>
    private sealed class CommitHook : DbTransactionInterceptor
    {
        internal Func<Task>? AfterNextCommit { get; set; }

        public override async Task TransactionCommittedAsync(
            DbTransaction transaction,
            TransactionEndEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            var action = AfterNextCommit;
            AfterNextCommit = null;
            if (action is not null)
            {
                await action();
            }
        }
    }
}
