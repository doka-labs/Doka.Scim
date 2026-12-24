using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    [Fact]
    public async Task PostBulk_Accepted_LocatesTheCompletionOfOperationZeroAndLinksTheDirectory()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var accepted = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(TwoDeletesBulk) { Async = true },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        var txn = Assert.Single(accepted.Headers.GetValues("Set-Txn"));
        Assert.EndsWith(
            "/AsyncResults/" + txn + "/0",
            accepted.Headers.Location?.AbsoluteUri,
            StringComparison.Ordinal);

        Assert.EndsWith(
            "/AsyncResults/" + txn,
            DirectoryOf(accepted)
                .AbsoluteUri,
            StringComparison.Ordinal);

        _authority.CanRun = true;
        var completion = await ScimSetCodec.VerifyAsync(
            await ResultAsync(
                Assert
                    .IsType<Uri>(accepted.Headers.Location)
                    .PathAndQuery["/scim/".Length..],
                cancellationToken),
            Authority.Issuer,
            Authority.Audience,
            _authority.Key);

        Assert.Equal(
            txn + ":0",
            completion
                .GetProperty("txn")
                .GetString());

        Assert.True(
            completion
                .GetProperty("events")
                .TryGetProperty(ScimEventUris.AsyncResponse, out _));

        using var directory = await SendAsync(
            HttpMethod.Get,
            DirectoryOf(accepted)
                .PathAndQuery["/scim/".Length..],
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, directory.StatusCode);
        Assert.Equal("application/linkset+json", directory.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task PostUser_Accepted_LocatesItsResultWithoutADirectoryLink()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var accepted = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(AliceUser) { Async = true },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        var txn = Assert.Single(accepted.Headers.GetValues("Set-Txn"));
        Assert.EndsWith("/AsyncResults/" + txn, accepted.Headers.Location?.AbsoluteUri, StringComparison.Ordinal);
        Assert.False(accepted.Headers.Contains("Link"));
    }

    [Fact]
    public async Task DeleteUser_AcceptedWithResourceLocation_LocatesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        await StartAsync(
            new AsyncHostOptions
            {
                Configure = builder
                    => builder.Services.AddSingleton(new ScimAsyncOptions { UseResourceLocation = true }),
            },
            cancellationToken);

        var id = await CreateUserAsync("located", cancellationToken);

        // Act
        using var accepted = await SendAsync(
            HttpMethod.Delete,
            "Users/" + id,
            new AsyncSend { Async = true },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        Assert.EndsWith("/Users/" + id, accepted.Headers.Location?.AbsoluteUri, StringComparison.Ordinal);
    }

    /// <summary>Reads the result directory an accepted Bulk request links with rel="linkset".</summary>
    private static Uri DirectoryOf(
        HttpResponseMessage accepted
    )
    {
        var link = Assert.Single(accepted.Headers.GetValues("Link"));
        Assert.EndsWith("; rel=\"linkset\"; type=\"application/linkset+json\"", link, StringComparison.Ordinal);

        return new Uri(link[1..link.IndexOf('>', StringComparison.Ordinal)]);
    }
}
