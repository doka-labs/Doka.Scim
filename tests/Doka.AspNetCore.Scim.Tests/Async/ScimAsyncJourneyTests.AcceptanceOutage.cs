namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    [Fact]
    public async Task AsyncBulkAcceptance_AccessUnavailableForACreate_Returns503WithoutStoringAnything()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var access = await StartWithFailingAccessAsync(cancellationToken);
        access.FailNext(ScimHttpStatusCodes.ServiceUnavailable);

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(AcceptanceBody("Bulk")) { Async = true },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Txn"));
        Assert.Equal(0, await CountUsersAsync(cancellationToken));
    }

    [Fact]
    public async Task AsyncBulkAcceptance_AccessUnavailableForAnExistingResource_Returns503WithoutChangingIt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var access = await StartWithFailingAccessAsync(cancellationToken);
        using var creating = await SendAsync(HttpMethod.Post, "Users", AcceptanceBody("Users"), cancellationToken);
        var id = (await ReadAsync(creating, cancellationToken))
            .GetProperty("id")
            .GetString();

        access.FailNext(ScimHttpStatusCodes.ServiceUnavailable);

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(
                """{"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":["""
                + $$"""{"method":"DELETE","path":"/Users/{{id}}"}]}""") { Async = true },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(1, await CountUsersAsync(cancellationToken));
    }

    [Fact]
    public async Task AsyncBulkAcceptance_AccessRefusedOnce_CompletesThroughTheNormalBulkPipeline()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var access = await StartWithFailingAccessAsync(cancellationToken);
        access.FailNext(ScimHttpStatusCodes.Forbidden);

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(AcceptanceBody("Bulk")) { Async = true },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, await CountUsersAsync(cancellationToken));
    }

    private async Task<FailingAccess> StartWithFailingAccessAsync(
        CancellationToken cancellationToken
    )
    {
        var access = new FailingAccess(_authority);
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        Client.Dispose();
        await StartAsync(
            new AsyncHostOptions
            {
                Configure = builder => builder.Services.AddSingleton<IScimProvisioningAccessResolver>(access),
            },
            cancellationToken);

        return access;
    }

    private async Task<int> CountUsersAsync(
        CancellationToken cancellationToken
    )
    {
        await using var scope = App.Services.CreateAsyncScope();

        return await scope
            .ServiceProvider
            .GetRequiredService<Host>()
            .Set<ScimUser>()
            .CountAsync(cancellationToken);
    }

    /// <summary>Fails the next access decision with a protocol error, as an unreachable grant store does.</summary>
    private sealed class FailingAccess : IScimProvisioningAccessResolver
    {
        private readonly IScimProvisioningAccessResolver _inner;
        private int _status;

        internal FailingAccess(
            IScimProvisioningAccessResolver inner
        )
        {
            _inner = inner;
        }

        public ValueTask<ScimProvisioningAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition resourceType,
            ScimProvisioningOperation operation,
            string? resourceId,
            CancellationToken cancellationToken
        ) => Interlocked.Exchange(ref _status, 0) is var status and not 0
            ? throw new ScimProtocolException(status, null, "The access decision failed.")
            : _inner.ResolveAsync(caller, resourceType, operation, resourceId, cancellationToken);

        internal void FailNext(
            int status
        ) => Volatile.Write(ref _status, status);
    }
}
