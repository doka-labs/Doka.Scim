using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Rest;

public sealed partial class ScimRestEndpointTests
{
    [Theory]
    [InlineData("GET")]
    [InlineData("PATCH")]
    public async Task Send_ModificationTimeAfterAClockAheadOfTheWallClock_SendsLastModifiedEqualToTheDate(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var now = new DateTimeOffset(
            2060,
            1,
            1,
            0,
            0,
            0,
            TimeSpan.Zero);

        var policy = new ScimProviderTestPolicy
        {
            RepresentationLastModified = (_, _) => now.AddYears(10),
            ConfigureServices = services => services.AddSingleton<TimeProvider>(new FixedClock(now)),
        };

        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(
            new HttpMethod(method),
            "/users/P-1",
            cancellationToken,
            method == "PATCH"
                ? Rename
                : null);

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Equal("Thu, 01 Jan 2060 00:00:00 GMT", answer.Headers[LastModifiedField]);
        Assert.Equal("Thu, 01 Jan 2060 00:00:00 GMT", answer.Headers["Date"]);
    }

    private sealed class FixedClock : TimeProvider
    {
        private readonly DateTimeOffset _now;

        internal FixedClock(
            DateTimeOffset now
        )
        {
            _now = now;
        }

        public override DateTimeOffset GetUtcNow() => _now;
    }
}
