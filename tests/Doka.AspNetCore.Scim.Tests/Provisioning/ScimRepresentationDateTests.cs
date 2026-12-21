using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed class ScimRepresentationDateTests
{
    private static readonly DateTimeOffset s_now = new(
        2060,
        1,
        1,
        0,
        0,
        0,
        TimeSpan.Zero);

    [Fact]
    public async Task Get_ModificationTimeAfterAClockAheadOfTheWallClock_SendsLastModifiedEqualToTheDate()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            RepresentationLastModified = (_, _) => s_now.AddYears(10),
            ConfigureServices = services => services.AddSingleton<TimeProvider>(new FixedClock(s_now)),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = (await host.CreateUserAsync("existing", cancellationToken))
            .GetProperty("id")
            .GetString();

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            new Uri(ScimProviderTestHost.BasePath + "/Users/" + id, UriKind.Relative));

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "client");

        // Act
        using var response = await host.Client.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(s_now, response.Content.Headers.LastModified);
        Assert.Equal(s_now, response.Headers.Date);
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
