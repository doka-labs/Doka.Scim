using Doka.AspNetCore.Scim.Admission;
using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Protocol.Admission;
using Microsoft.AspNetCore.Http;

namespace Doka.AspNetCore.Scim.Tests.Admission;

/// <summary>Requests to a registered resource type draw from the same local capacity as User requests.</summary>
public sealed class ScimCustomTypeAdmissionHttpTests
{
    private const string Occupied = "The configured SCIM operation capacity is occupied.";

    public static TheoryData<string> Requests =>
    [
        "POST /Devices",
        "GET /Devices/{id}",
        "GET /Devices",
        "PUT /Devices/{id}",
        "PATCH /Devices/{id}",
        "DELETE /Devices/{id}",
    ];

    [Theory]
    [MemberData(nameof(Requests))]
    public async Task Request_WhileTheCapacityIsOccupied_Returns503WithoutEffect(
        string request
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var id = await CreateAsync(host, cancellationToken);
        var before = await StateAsync(host, cancellationToken);

        HttpResponseMessage rejected;
        await using (await HoldAsync(host, cancellationToken))
        {
            // Act
            rejected = await SendAsync(host, request, id, cancellationToken);
        }

        // Assert
        using (rejected)
        {
            var error = await rejected.ReadJsonAsync(cancellationToken);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, rejected.StatusCode);
            Assert.False(error.TryGetProperty("scimType", out _));
            Assert.Equal(
                Occupied,
                error
                    .GetProperty("detail")
                    .GetString());
        }

        Assert.Equal(before, await StateAsync(host, cancellationToken));
    }

    [Theory]
    [MemberData(nameof(Requests))]
    public async Task Request_AfterTheCapacityIsReleased_IsProcessed(
        string request
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var id = await CreateAsync(host, cancellationToken);
        await using (await HoldAsync(host, cancellationToken)) { }

        // Act
        using var response = await SendAsync(host, request, id, cancellationToken);

        // Assert
        Assert.True(
            (int)response.StatusCode is >= 200 and < 300,
            $"{request}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(cancellationToken)}");
    }

    private static Task<ScimProviderTestHost> StartAsync(
        CancellationToken cancellationToken
    )
    {
        var policy = new ScimProviderTestPolicy
        {
            ConfigureServices = services => services.AddSingleton(new ScimAdmissionOptions { Capacity = 1 }),
        };

        policy.ProvisionedTypes.Add("Device");

        return ScimProviderTestHost.StartAsync(policy, cancellationToken);
    }

    private static async Task<string> CreateAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    )
    {
        using var created = await host.ExchangeAsync(
            HttpMethod.Post,
            "/Devices",
            cancellationToken,
            Device("existing"));

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        return (await created.ReadJsonAsync(cancellationToken)).Id();
    }

    private static async Task<string> StateAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    )
    {
        using var response = await host.ExchangeAsync(HttpMethod.Get, "/Devices?sortBy=id", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return string.Join(
            '\n',
            await host.CountAsync<ScimJournalEntry>(cancellationToken),
            await host.CountAsync<ScimResourceRecord>(cancellationToken),
            await response.Content.ReadAsStringAsync(cancellationToken));
    }

    private static async Task<IScimAdmissionLease> HoldAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    ) => await ScimAdmission.EnterAsync(new DefaultHttpContext { RequestServices = host.Services }, cancellationToken);

    private static Task<HttpResponseMessage> SendAsync(
        ScimProviderTestHost host,
        string request,
        string id,
        CancellationToken cancellationToken
    )
    {
        var separator = request.IndexOf(' ', StringComparison.Ordinal);
        var method = new HttpMethod(request[..separator]);
        var path = request[(separator + 1)..]
            .Replace("{id}", id, StringComparison.Ordinal);

        var body = method.Method switch
        {
            "POST" => Device("created"),
            "PUT" => Device("changed"),
            "PATCH" => $$"""{"schemas":["{{ScimTestExchange.PatchSchema}}"],"Operations":["""
                + """{"op":"replace","path":"displayName","value":"changed"}]}""",
            _ => null,
        };

        return host.ExchangeAsync(method, path, cancellationToken, body);
    }

    private static string Device(
        string displayName
    ) => $$"""
        {"schemas":["{{ScimDeviceResourceTypes.Device.BaseSchema.Id}}"],"active":true,"displayName":"{{displayName}}"}
        """;
}
