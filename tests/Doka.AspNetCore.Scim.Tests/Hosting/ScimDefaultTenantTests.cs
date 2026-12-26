namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimDefaultTenantTests
{
    private const string Channel = "single";

    [Fact]
    public async Task PostUsers_ChannelWithoutATenant_StoresTheUserInTheDefaultTenant()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);

        // Act
        await host.CreateUserAsync("alice", cancellationToken);

        // Assert
        Assert.Equal(
            1,
            await host.CountAsync<ScimResourceRecord>(
                resource => EF.Property<string>(resource, "TenantId") == "default",
                cancellationToken));
    }

    [Fact]
    public async Task GetUsers_ChannelWithoutATenant_ReadsTheDefaultTenant()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        await host.CreateUserAsync("alice", cancellationToken);

        // Act
        var users = await host.ReadAsync(HttpMethod.Get, "/Users", HttpStatusCode.OK, cancellationToken);

        // Assert
        Assert.Equal(
            "alice",
            Assert
                .Single(
                    users
                        .GetProperty("Resources")
                        .EnumerateArray())
                .GetProperty("userName")
                .GetString());
    }

    private static Task<ScimProviderTestHost> StartAsync(
        CancellationToken cancellationToken
    ) => ScimProviderTestHost.StartAsync(
        new ScimProviderTestPolicy
        {
            ChannelTenants = [],
            Connection = _ => ("default", ScimProviderTestPolicy.SourceId, "client"),
            ChannelOf = _ => Channel,
            ExtraChannels = catalog =>
            [
                new ScimChannel(
                    Channel,
                    ScimChannelKind.Scim,
                    ScimTestChannels.All,
                    [],
                    catalog
                        .ResourceTypes
                        .Select(ScimTestChannels.Full)
                        .ToList()),
            ],
        },
        cancellationToken);
}
