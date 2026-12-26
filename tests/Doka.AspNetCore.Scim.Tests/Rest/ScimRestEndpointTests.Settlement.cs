using Doka.AspNetCore.Scim.Tests.Hosting;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Doka.AspNetCore.Scim.Tests.Rest;

public sealed partial class ScimRestEndpointTests
{
    [Fact]
    public async Task Post_ReceiptCannotBeStoredAfterTheCommit_ReturnsTheCreatedRecord()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(
            cancellationToken,
            new ScimProviderTestPolicy
            {
                ConfigureServices = services => services.Replace(
                    ServiceDescriptor.Singleton<IScimIdempotencyStore, UnsettledStore>()),
            });

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Post,
            "/users/P-9",
            cancellationToken,
            Grace,
            idempotencyKey: "\"client-key\"");

        // Assert
        Assert.Equal(HttpStatusCode.Created, answer.Status);
    }

    private sealed class UnsettledStore : IScimIdempotencyStore
    {
        public Task<ScimIdempotencyEntry?> ReserveAsync(
            string key,
            byte[] fingerprint,
            DateTimeOffset expiresAt,
            CancellationToken cancellationToken
        ) => Task.FromResult<ScimIdempotencyEntry?>(null);

        public Task CompleteAsync(
            string key,
            ScimIdempotencyReceipt receipt,
            CancellationToken cancellationToken
        ) => throw new TimeoutException("The store does not answer.");

        public Task ReleaseAsync(
            string key,
            CancellationToken cancellationToken
        ) => throw new TimeoutException("The store does not answer.");
    }
}
