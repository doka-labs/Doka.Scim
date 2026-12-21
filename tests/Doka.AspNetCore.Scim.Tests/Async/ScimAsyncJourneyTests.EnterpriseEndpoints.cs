namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    [Fact]
    public async Task PostDevice_WithAnAssignedTelemetryEndpoint_ReturnsTheAssignedEndpointsInsteadOfTheClientValues()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var device = await ArrangeTelemetryDeviceAsync(cancellationToken);

        // Act
        using var created = await SendAsync(HttpMethod.Post, "Devices", device, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        AssertAssignedEndpoints(await ReadAsync(created, cancellationToken));
    }

    [Fact]
    public async Task GetDevice_CreatedWithAnAssignedTelemetryEndpoint_HasTheAssignedEndpoints()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var target = await CreateTelemetryDeviceAsync(cancellationToken);

        // Act
        using var stored = await SendAsync(HttpMethod.Get, target, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, stored.StatusCode);
        AssertAssignedEndpoints(await ReadAsync(stored, cancellationToken));
    }

    [Fact]
    public async Task PatchDevice_AssignedTelemetryEndpoint_Returns400Mutability()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var target = await CreateTelemetryDeviceAsync(cancellationToken);

        // Act
        using var refused = await SendAsync(HttpMethod.Patch, target, TelemetryEndpointPatch(), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        var error = await ReadAsync(refused, cancellationToken);
        Assert.Equal(
            "mutability",
            error
                .GetProperty("scimType")
                .GetString());

        Assert.Equal(
            "The operation cannot modify the selected attribute.",
            error
                .GetProperty("detail")
                .GetString());
    }

    [Fact]
    public async Task PatchDevice_AssignedTelemetryEndpoint_KeepsTheRevision()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var target = await CreateTelemetryDeviceAsync(cancellationToken);
        using var before = await SendAsync(HttpMethod.Get, target, cancellationToken);
        RequireOutcome(HttpStatusCode.OK, before.StatusCode);

        // Act
        using var refused = await SendAsync(HttpMethod.Patch, target, TelemetryEndpointPatch(), cancellationToken);

        // Assert
        using var after = await SendAsync(HttpMethod.Get, target, cancellationToken);
        Assert.Equal(before.Headers.ETag, after.Headers.ETag);
    }

    private static void AssertAssignedEndpoints(
        JsonElement resource
    )
    {
        var endpoints = resource.GetProperty(ScimSchemaUris.EndpointApplications);
        Assert.Equal(
            TelemetryRoute.Control,
            endpoints
                .GetProperty("deviceControlEnterpriseEndpoint")
                .GetString());

        Assert.Equal(
            TelemetryRoute.Telemetry,
            endpoints
                .GetProperty("telemetryEnterpriseEndpoint")
                .GetString());
    }

    private static string TelemetryEndpointPatch() => $$"""
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
         {"op":"replace","path":"{{ScimSchemaUris.EndpointApplications}}:telemetryEnterpriseEndpoint",
         "value":"https://client.invalid/other"}]}
        """;

    /// <summary>
    /// Restarts with an enterprise endpoint resolver that assigns both endpoints, enrolls a telemetry app, and returns
    /// a device body that names client endpoints and the app.
    /// </summary>
    private async Task<string> ArrangeTelemetryDeviceAsync(
        CancellationToken cancellationToken
    )
    {
        const string schema = ScimSchemaUris.EndpointApplications;
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        await StartAsync(
            new AsyncHostOptions
            {
                Configure = builder
                    => builder.Services.AddSingleton<IScimEnterpriseEndpointResolver, TelemetryRoute>(),
            },
            cancellationToken);

        _authority.AgreedRetrieval = true;
        var app = JsonSerializer.Serialize(
            new
            {
                schemas = new[] { ScimDeviceSchemas.EndpointApp.Id },
                applicationName = "collector",
                applicationType = "telemetry",
            });

        using var enrolled = await SendAsync(HttpMethod.Post, "EndpointApps", app, cancellationToken);
        RequireOutcome(HttpStatusCode.Created, enrolled.StatusCode);
        var appId = (await ReadAsync(enrolled, cancellationToken))
            .GetProperty("id")
            .GetString();

        return $$$"""
            {"schemas":["{{{ScimDeviceSchemas.Device.Id}}}","{{{schema}}}"],"active":true,
             "{{{schema}}}":{"deviceControlEnterpriseEndpoint":"https://client.invalid/control",
             "telemetryEnterpriseEndpoint":"https://client.invalid/telemetry","applications":[{"value":"{{{appId}}}"}]}}
            """;
    }

    private async Task<string> CreateTelemetryDeviceAsync(
        CancellationToken cancellationToken
    )
    {
        var device = await ArrangeTelemetryDeviceAsync(cancellationToken);
        using var created = await SendAsync(HttpMethod.Post, "Devices", device, cancellationToken);
        RequireOutcome(HttpStatusCode.Created, created.StatusCode);

        return "Devices/"
            + (await ReadAsync(created, cancellationToken))
            .GetProperty("id")
            .GetString();
    }

    private sealed class TelemetryRoute : IScimEnterpriseEndpointResolver
    {
        internal const string Control = "https://gateway.example/control";
        internal const string Telemetry = "https://gateway.example/telemetry";

        public Task<ScimEnterpriseEndpoints?> ResolveAsync(
            DbContext context,
            ScimProvisioningScope scope,
            string deviceId,
            IReadOnlyList<string> endpointApplicationIds,
            CancellationToken cancellationToken
        ) => Task.FromResult<ScimEnterpriseEndpoints?>(new ScimEnterpriseEndpoints(Control, Telemetry));
    }
}
