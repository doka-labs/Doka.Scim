using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

/// <summary>A PATCH to a registered resource type observes the same operation limit as a User PATCH.</summary>
public sealed class ScimPatchOperationLimitTests
{
    private const string LimitDetail = "The PATCH operation count exceeds the configured limit.";

    [Fact]
    public async Task PatchDevice_TwoOperationsUnderALimitOfTwo_AppliesThemInOrder()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var id = await CreateAsync(host, cancellationToken);

        // Act
        using var response = await host.ExchangeAsync(HttpMethod.Patch, "/Devices/" + id, cancellationToken, Patch(2));
        var device = await host.ReadAsync(HttpMethod.Get, "/Devices/" + id, HttpStatusCode.OK, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            "Changed 2",
            device
                .GetProperty("displayName")
                .GetString());
    }

    [Fact]
    public async Task PatchDevice_ThreeOperationsUnderALimitOfTwo_Returns400WithoutEffect()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var id = await CreateAsync(host, cancellationToken);
        var before = await host.ReadAsync(HttpMethod.Get, "/Devices/" + id, HttpStatusCode.OK, cancellationToken);

        // Act
        var (status, error) = await host.AnswerAsync(HttpMethod.Patch, "/Devices/" + id, cancellationToken, Patch(3));
        var after = await host.ReadAsync(HttpMethod.Get, "/Devices/" + id, HttpStatusCode.OK, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, status);
        ScimTestExchange.AssertError(error, "400", null, LimitDetail);
        Assert.Equal(before.GetRawText(), after.GetRawText());
    }

    private static Task<ScimProviderTestHost> StartAsync(
        CancellationToken cancellationToken
    )
    {
        var policy = new ScimProviderTestPolicy
        {
            ConfigureServices = services => services.AddSingleton(
                new ScimRequestBodyOptions { MaximumPatchOperations = 2 }),
        };

        policy.ProvisionedTypes.Add("Device");

        return ScimProviderTestHost.StartAsync(policy, cancellationToken);
    }

    private static async Task<string> CreateAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    )
    {
        var schema = ScimDeviceResourceTypes.Device.BaseSchema.Id;
        var created = await host.ReadAsync(
            HttpMethod.Post,
            "/Devices",
            HttpStatusCode.Created,
            cancellationToken,
            $$"""{"schemas":["{{schema}}"],"active":true,"displayName":"probe"}""");

        return created.Id();
    }

    private static string Patch(
        int operations
    ) => $$"""{"schemas":["{{ScimTestExchange.PatchSchema}}"],"Operations":["""
        + string.Join(
            ",",
            Enumerable
                .Range(1, operations)
                .Select(index => $$"""{"op":"replace","path":"displayName","value":"Changed {{index}}"}"""))
        + "]}";
}
