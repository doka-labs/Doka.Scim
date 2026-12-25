using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    [Theory]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    public async Task GetBulkChild_ReservedDeviceBulkResumedAfterARestart_KeepsEachPartTransactionAndReservedSubject(
        bool allowEnrollment,
        int index
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var bulk = await AcceptReservedDeviceBulkAsync(allowEnrollment, cancellationToken);

        // Act
        var claims = await ReadDeviceBulkCompletionAsync(bulk.Txn, index, cancellationToken);

        // Assert
        Assert.Equal(
            ScimSecurityEvents.BulkTransaction(bulk.Txn, index),
            claims
                .GetProperty("txn")
                .GetString());

        string[] subjects = ["/Devices/" + bulk.DeviceId, "/EndpointApps/" + bulk.AppId];
        Assert.Equal(
            subjects[index],
            claims
                .GetProperty("sub_id")
                .GetProperty("uri")
                .GetString());
    }

    [Fact]
    public async Task GetBulkChild_EndpointAppResumedWithAgreedRetrieval_CompletesWithoutTheClientToken()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var bulk = await AcceptReservedDeviceBulkAsync(true, cancellationToken);

        // Act
        var claims = await ReadDeviceBulkCompletionAsync(bulk.Txn, 1, cancellationToken);

        // Assert
        var app = claims
            .GetProperty("events")
            .GetProperty(ScimEventUris.AsyncResponse);

        Assert.Equal(
            "201",
            app
                .GetProperty("status")
                .GetString());

        Assert.DoesNotContain("clientToken", app.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetBulkChild_EndpointAppResumedWithoutAgreedRetrieval_CompletesWith403()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var bulk = await AcceptReservedDeviceBulkAsync(false, cancellationToken);

        // Act
        var claims = await ReadDeviceBulkCompletionAsync(bulk.Txn, 1, cancellationToken);

        // Assert
        var app = claims
            .GetProperty("events")
            .GetProperty(ScimEventUris.AsyncResponse);

        Assert.Equal(
            "403",
            app
                .GetProperty("status")
                .GetString());

        Assert.DoesNotContain("clientToken", app.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetBulkChild_DeviceReferencingAnEnrolledApp_CompletesWithoutTheClientToken()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var bulk = await AcceptReservedDeviceBulkAsync(true, cancellationToken);
        await ReadDeviceBulkCompletionAsync(bulk.Txn, 1, cancellationToken);

        // Act
        var claims = await ReadDeviceBulkCompletionAsync(bulk.Txn, 0, cancellationToken);

        // Assert
        var device = claims
            .GetProperty("events")
            .GetProperty(ScimEventUris.AsyncResponse);

        Assert.Equal(
            "201",
            device
                .GetProperty("status")
                .GetString());

        Assert.DoesNotContain("clientToken", device.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetBulkChild_DeviceReferencingAnAppThatFailed_CompletesWith400()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var bulk = await AcceptReservedDeviceBulkAsync(false, cancellationToken);
        await ReadDeviceBulkCompletionAsync(bulk.Txn, 1, cancellationToken);

        // Act
        var claims = await ReadDeviceBulkCompletionAsync(bulk.Txn, 0, cancellationToken);

        // Assert
        var device = claims
            .GetProperty("events")
            .GetProperty(ScimEventUris.AsyncResponse);

        Assert.Equal(
            "400",
            device
                .GetProperty("status")
                .GetString());

        Assert.DoesNotContain("clientToken", device.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetBulkChild_DeviceReferencingARejectedApp_ReportsInvalidValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var bulk = await AcceptReservedDeviceBulkAsync(false, cancellationToken);
        await ReadDeviceBulkCompletionAsync(bulk.Txn, 1, cancellationToken);

        // Act
        var claims = await ReadDeviceBulkCompletionAsync(bulk.Txn, 0, cancellationToken);

        // Assert
        Assert.Equal(
            "invalidValue",
            claims
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse)
                .GetProperty("response")
                .GetProperty("scimType")
                .GetString());
    }

    [Fact]
    public async Task GetDeviceAndEndpointApp_AfterTheResumedBulkEnrolledTheApp_ReturnsBoth()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var bulk = await CompleteReservedDeviceBulkAsync(true, cancellationToken);

        // Act
        using var enrolled = await SendAsync(HttpMethod.Get, "EndpointApps/" + bulk.AppId, cancellationToken);
        using var read = await SendAsync(HttpMethod.Get, "Devices/" + bulk.DeviceId, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal(HttpStatusCode.OK, enrolled.StatusCode);
    }

    [Fact]
    public async Task GetDeviceAndEndpointApp_AfterTheResumedBulkRefusedTheApp_ReturnsNeither()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var bulk = await CompleteReservedDeviceBulkAsync(false, cancellationToken);

        // Act
        using var enrolled = await SendAsync(HttpMethod.Get, "EndpointApps/" + bulk.AppId, cancellationToken);
        using var read = await SendAsync(HttpMethod.Get, "Devices/" + bulk.DeviceId, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, enrolled.StatusCode);
    }

    [Fact]
    public async Task GetDevice_AfterTheResumedBulk_ReferencesTheEnrolledAppAndItsEnterpriseEndpoint()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var bulk = await CompleteReservedDeviceBulkAsync(true, cancellationToken);

        // Act
        using var read = await SendAsync(HttpMethod.Get, "Devices/" + bulk.DeviceId, cancellationToken);

        // Assert
        var endpoints = (await ReadAsync(read, cancellationToken)).GetProperty(ScimSchemaUris.EndpointApplications);

        Assert.Equal(
            "https://control.example/" + bulk.DeviceId,
            endpoints
                .GetProperty("deviceControlEnterpriseEndpoint")
                .GetString());

        Assert.False(endpoints.TryGetProperty("telemetryEnterpriseEndpoint", out _));
        var application = Assert.Single(
            endpoints
                .GetProperty("applications")
                .EnumerateArray());

        Assert.Equal(
            bulk.AppId,
            application
                .GetProperty("value")
                .GetString());

        Assert.Equal(
            Authority.Issuer + "/EndpointApps/" + bulk.AppId,
            application
                .GetProperty("$ref")
                .GetString());
    }

    [Fact]
    public async Task GetDevice_AfterTheResumedBulkFromAnotherSource_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var bulk = await CompleteReservedDeviceBulkAsync(true, cancellationToken);

        // Act
        using var foreign = await SendAsync(
            HttpMethod.Get,
            "Devices/" + bulk.DeviceId,
            new AsyncSend { Actor = "other-source" },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
    }

    /// <summary>
    /// Accepts a deferred bulk whose device references an endpoint app created later in the same bulk, reads both
    /// reserved subjects, and restarts with an enterprise endpoint resolver before the worker runs.
    /// </summary>
    private async Task<ReservedDeviceBulk> AcceptReservedDeviceBulkAsync(
        bool allowEnrollment,
        CancellationToken cancellationToken
    )
    {
        const string schema = ScimSchemaUris.EndpointApplications;
        _authority.AgreedRetrieval = allowEnrollment;
        var request = $$$$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
            {"method":"POST","path":"/Devices","bulkId":"sensor",
            "data":{"schemas":["{{{{ScimDeviceSchemas.Device.Id}}}}","{{{{schema}}}}"],"active":true,
             "{{{{schema}}}}":{"applications":[{"value":"bulkId:app"}]}}},
            {"method":"POST","path":"/EndpointApps","bulkId":"app",
            "data":{"schemas":["{{{{ScimDeviceSchemas.EndpointApp.Id}}}}"],"applicationName":"gateway",
            "applicationType":"deviceControl"}}]}
            """;

        using var accepted = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(request) { Async = true },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, accepted.StatusCode);
        var txn = accepted
            .Headers
            .GetValues("Set-Txn")
            .Single();

        var deviceId = await ReadPendingSubjectAsync(txn, 0, cancellationToken);
        var appId = await ReadPendingSubjectAsync(txn, 1, cancellationToken);
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        await StartAsync(
            new AsyncHostOptions
            {
                Configure = builder
                    => builder.Services.AddSingleton<IScimEnterpriseEndpointResolver, EnterpriseRoute>(),
            },
            cancellationToken);

        _authority.CanRun = true;

        return new ReservedDeviceBulk(txn, deviceId, appId);
    }

    private async Task<ReservedDeviceBulk> CompleteReservedDeviceBulkAsync(
        bool allowEnrollment,
        CancellationToken cancellationToken
    )
    {
        var bulk = await AcceptReservedDeviceBulkAsync(allowEnrollment, cancellationToken);
        await ReadDeviceBulkCompletionAsync(bulk.Txn, 1, cancellationToken);
        await ReadDeviceBulkCompletionAsync(bulk.Txn, 0, cancellationToken);

        return bulk;
    }

    private async Task<string> ReadPendingSubjectAsync(
        string txn,
        int index,
        CancellationToken cancellationToken
    )
    {
        await using var lifetime = App.Services.CreateAsyncScope();
        var store = lifetime.ServiceProvider.GetRequiredService<IScimAsyncStore>();
        var pending = await store.FindAsync(
            ScimSecurityEvents.BulkTransaction(txn, index),
            s_originalScope,
            cancellationToken);

        if (pending is null)
        {
            throw new InvalidOperationException("The arranged value pending is missing.");
        }

        if (pending.Completed is not null)
        {
            throw new InvalidOperationException("An arranged value is unexpectedly present.");
        }

        return pending.Intent.SubjectId;
    }

    private async Task<JsonElement> ReadDeviceBulkCompletionAsync(
        string txn,
        int index,
        CancellationToken cancellationToken
    )
    {
        var token = await ResultAsync(
            "AsyncResults/" + txn + "/" + index.ToString(CultureInfo.InvariantCulture),
            cancellationToken);

        return ScimSetCodec.Verify(token, Authority.Issuer, Authority.Audience, _authority.Key);
    }

    private sealed record ReservedDeviceBulk(
        string Txn,
        string DeviceId,
        string AppId
    );

    private sealed class EnterpriseRoute : IScimEnterpriseEndpointResolver
    {
        public Task<ScimEnterpriseEndpoints?> ResolveAsync(
            DbContext context,
            ScimProvisioningScope scope,
            string deviceId,
            IReadOnlyList<string> endpointApplicationIds,
            CancellationToken cancellationToken
        ) => Task.FromResult<ScimEnterpriseEndpoints?>(
            new ScimEnterpriseEndpoints("https://control.example/" + deviceId));
    }
}
