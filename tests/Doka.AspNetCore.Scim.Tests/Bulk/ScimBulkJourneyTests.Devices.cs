namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkJourneyTests
{
    private const string Applications = ScimSchemaUris.EndpointApplications;

    private static readonly string s_sensorCreate = $$$$"""
        {"method":"POST","path":"/Devices","bulkId":"sensor","data":{"schemas":["{{{{ScimDeviceSchemas.Device.Id}}}}",
        "{{{{Applications}}}}"],"active":true,
         "{{{{Applications}}}}":{"applications":[{"value":"bulkId:app"}]}}}
        """;

    private static readonly string s_gatewayCreate = JsonSerializer.Serialize(
        new
        {
            method = "POST",
            path = "/EndpointApps",
            bulkId = "app",
            data = new
            {
                schemas = new[] { ScimDeviceSchemas.EndpointApp.Id },
                applicationName = "gateway",
                applicationType = "deviceControl",
            },
        });

    [Fact]
    public async Task PostBulk_DeviceReferencingALaterEndpointApp_PersistsTheCreatedApplication()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        var operations = $$$$"""
            {"method":"POST","path":"/Devices","bulkId":"sensor",
            "data":{"schemas":["{{{{ScimDeviceSchemas.Device.Id}}}}","{{{{Applications}}}}"],"active":true,
             "{{{{Applications}}}}":{"applications":[{"value":"bulkId:app"}]}}},
            {"method":"POST","path":"/EndpointApps","bulkId":"app",
            "data":{"schemas":["{{{{ScimDeviceSchemas.EndpointApp.Id}}}}"],"applicationName":"gateway",
            "applicationType":"deviceControl"}}
            """;

        // Act
        using var response = await host.PostAsync(operations, cancellationToken);
        var results = response.Operations;
        var persisted = await host.GetResourceAsync(
            s_owner,
            ScimDeviceResourceTypes.Device,
            ResourceId(results[0]),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.Status);
        Assert.Equal("201", Text(results[1], "status"));
        Assert.Equal("201", Text(results[0], "status"));
        Assert.NotNull(persisted);
        var target = Assert.Single(
            persisted
                .Resource
                .GetProperty(Applications)
                .GetProperty("applications")
                .EnumerateArray());

        Assert.Equal(ResourceId(results[1]), Text(target, "value"));
        Assert.Equal(Text(results[1], "location"), Text(target, "$ref"));
    }

    [Theory]
    [InlineData(false, "404")]
    [InlineData(true, "403")]
    public async Task PostBulk_DeviceOfAnotherActor_FailsOnlyThatOperationWithTheConfiguredObjectPolicy(
        bool disclose,
        string denied
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        using var created = await host.ArrangeAsync(s_sensorCreate + "," + s_gatewayCreate, cancellationToken);
        var sensorId = ResourceId(
            created
                .RootElement
                .GetProperty("Operations")[0]);

        host.Isolation.Actor = "peer";
        host.Isolation.DiscloseObjectDenial = disclose;
        var operations = $$$"""
            {"method":"DELETE","path":"/Devices/{{{sensorId}}}"},
            {"method":"POST","path":"/Users","bulkId":"after",
            "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"after"}}
            """;

        // Act
        using var reply = await host.PostAsync(operations, cancellationToken);
        var kept = await host.GetResourceAsync(s_owner, ScimDeviceResourceTypes.Device, sensorId, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        Assert.Equal([denied, "201"], Statuses(reply.Operations));
        Assert.NotNull(kept);
        Assert.Equal(1, await host.CountAsync<ScimUser>(cancellationToken));
    }

    [Fact]
    public async Task PostBulk_FilteredPatchWithANewBulkReference_ReplacesTheApplication()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        using var created = await host.ArrangeAsync(s_sensorCreate + "," + s_gatewayCreate, cancellationToken);
        var first = created.RootElement.GetProperty("Operations");
        var sensorId = ResourceId(first[0]);
        var oldId = ResourceId(first[1]);

        // Act
        using var changed = await host.PostAsync(
            FilteredPatch(sensorId, "") + "," + s_gatewayCreate,
            cancellationToken);

        var results = changed.Operations;
        var newId = ResourceId(results[1]);
        var saved = await host.GetResourceAsync(s_owner, ScimDeviceResourceTypes.Device, sensorId, cancellationToken);
        var newApp = await host.GetResourceAsync(
            s_owner,
            ScimDeviceResourceTypes.EndpointApp,
            newId,
            cancellationToken);

        var oldApp = await host.GetResourceAsync(
            s_owner,
            ScimDeviceResourceTypes.EndpointApp,
            oldId,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, changed.Status);
        Assert.Equal("201", Text(results[1], "status"));
        Assert.Equal("200", Text(results[0], "status"));
        Assert.NotEqual(oldId, newId);
        Assert.NotNull(saved);
        Assert.Equal(2, saved.Revision);
        var kept = Assert.Single(
            saved
                .Resource
                .GetProperty(Applications)
                .GetProperty("applications")
                .EnumerateArray());

        Assert.Equal(newId, Text(kept, "value"));
        Assert.Equal(Text(results[1], "location"), Text(kept, "$ref"));
        Assert.NotNull(newApp);
        Assert.NotNull(oldApp);
    }

    [Fact]
    public async Task PostBulk_FilteredPatchRemovingTheFinalApplication_RollsBackThePatchAndKeepsTheNewApplication()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        using var created = await host.ArrangeAsync(s_sensorCreate + "," + s_gatewayCreate, cancellationToken);
        var first = created.RootElement.GetProperty("Operations");
        var sensorId = ResourceId(first[0]);
        var oldId = ResourceId(first[1]);
        const string finalRemoval =
            $$$$""",{"op":"remove","path":"{{{{Applications}}}}:applications[value eq \"bulkId:app\"]"}""";

        // Act
        using var changed = await host.PostAsync(
            FilteredPatch(sensorId, finalRemoval) + "," + s_gatewayCreate,
            cancellationToken);

        var results = changed.Operations;
        var newId = ResourceId(results[1]);
        var saved = await host.GetResourceAsync(s_owner, ScimDeviceResourceTypes.Device, sensorId, cancellationToken);
        var newApp = await host.GetResourceAsync(
            s_owner,
            ScimDeviceResourceTypes.EndpointApp,
            newId,
            cancellationToken);

        var oldApp = await host.GetResourceAsync(
            s_owner,
            ScimDeviceResourceTypes.EndpointApp,
            oldId,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, changed.Status);
        Assert.Equal("201", Text(results[1], "status"));
        Assert.Equal("400", Text(results[0], "status"));
        Assert.NotEqual(oldId, newId);
        Assert.NotNull(saved);
        Assert.Equal(1, saved.Revision);
        var kept = Assert.Single(
            saved
                .Resource
                .GetProperty(Applications)
                .GetProperty("applications")
                .EnumerateArray());

        Assert.Equal(oldId, Text(kept, "value"));
        Assert.Equal(Text(first[1], "location"), Text(kept, "$ref"));
        Assert.NotNull(newApp);
        Assert.NotNull(oldApp);
    }

    private static string FilteredPatch(
        string sensorId,
        string finalRemoval
    ) => $$$$"""
        {"method":"PATCH","path":"/Devices/{{{{sensorId}}}}",
        "data":{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
         {"op":"add","path":"{{{{Applications}}}}:applications","value":[{"value":"bulkId:app"}]},
         {"op":"remove","path":"{{{{Applications}}}}:applications[value ne \"bulkId:app\"]"}{{{{finalRemoval}}}}]}}
        """;
}
