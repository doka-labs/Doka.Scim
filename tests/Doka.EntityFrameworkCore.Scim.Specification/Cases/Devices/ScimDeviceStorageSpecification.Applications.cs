namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimDeviceStorageSpecification<TServer>
{
    private const string Applications = ScimSchemaUris.EndpointApplications;

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task SearchAsync_ApplicationIdInAnotherCase_FindsEveryDeviceThatReferencesIt(
        int databaseLevel,
        int efLevel,
        bool upper
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var app = await lab.ArrangeAsync(ScimDeviceStorageLab.EndpointApp, TokenApp("controls"));
        var other = await lab.ArrangeAsync(ScimDeviceStorageLab.EndpointApp, TokenApp("other"));
        var first = await lab.ArrangeAsync(ScimDeviceStorageLab.Device, DeviceWith(app));
        var second = await lab.ArrangeAsync(ScimDeviceStorageLab.Device, DeviceWith(app, other));
        await lab.ArrangeAsync(ScimDeviceStorageLab.Device, DeviceWith(other));
        var spelling = upper
            ? app.ToUpperInvariant()
            : char.ToUpperInvariant(app[0]) + app[1..];

        // Act
        var found = await lab.FindAsync(
            ScimDeviceStorageLab.Device,
            Applications + ":applications.value eq \"" + spelling + "\"");

        // Assert
        Assert.Equal(Sorted(first, second), found);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_AnotherLiveApplication_StoresItsCanonicalReferenceUnderOneRevision(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var old = await lab.ArrangeAsync(ScimDeviceStorageLab.EndpointApp, TokenApp("old"));
        var next = await lab.ArrangeAsync(ScimDeviceStorageLab.EndpointApp, TokenApp("next"));
        var device = await lab.CreateAsync(ScimDeviceStorageLab.Device, DeviceWith(old));

        // Act
        var replaced = await lab.ReplaceAsync(
            ScimDeviceStorageLab.Device,
            ScimDeviceStorageLab.IdOf(device),
            DeviceWith(next.ToUpperInvariant()));

        // Assert
        Assert.Equal(device.Revision + 1, replaced.Revision);
        var reference = Assert.Single(
            replaced
                .Resource
                .GetProperty(Applications)
                .GetProperty("applications")
                .EnumerateArray());

        Assert.Equal(
            (next, ScimDeviceStorageLab.ServiceBase + "EndpointApps/" + next),
            (reference
                .GetProperty("value")
                .GetString(), reference
                .GetProperty("$ref")
                .GetString()));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_UnknownApplication_Throws400AndKeepsTheDevice(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var app = await lab.ArrangeAsync(ScimDeviceStorageLab.EndpointApp, TokenApp("controls"));
        var device = await lab.CreateAsync(ScimDeviceStorageLab.Device, DeviceWith(app));
        var id = ScimDeviceStorageLab.IdOf(device);

        // Act
        var failure = await Record.ExceptionAsync(() => lab.ReplaceAsync(
            ScimDeviceStorageLab.Device,
            id,
            DeviceWith("5f0c1f0e-9d3e-4a4a-8a53-1f7f3f0b8d11")));

        // Assert
        Assert.Equal(
            400,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);

        Assert.Equal(device.Revision, (await lab.ReadAsync(ScimDeviceStorageLab.Device, id)).Revision);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_ReferenceToADeletedApplicationLeftOut_RemovesTheReference(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var app = await lab.ArrangeAsync(ScimDeviceStorageLab.EndpointApp, TokenApp("controls"));
        var device = await lab.ArrangeAsync(ScimDeviceStorageLab.Device, DeviceWith(app));
        await lab.DeleteAsync(ScimDeviceStorageLab.EndpointApp, app);

        // Act
        var failure = await Record.ExceptionAsync(() => lab.ReplaceAsync(
            ScimDeviceStorageLab.Device,
            device,
            PlainDevice()));

        // Assert
        Assert.Null(failure);
        Assert.False(
            (await lab.ReadAsync(ScimDeviceStorageLab.Device, device)).Resource.TryGetProperty(Applications, out _));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_SameValueAfterTheApplicationWasDeleted_KeepsTheRevision(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var app = await lab.ArrangeAsync(ScimDeviceStorageLab.EndpointApp, TokenApp("controls"));
        var device = await lab.CreateAsync(ScimDeviceStorageLab.Device, DeviceWith(app));
        await lab.DeleteAsync(ScimDeviceStorageLab.EndpointApp, app);

        // Act
        var same = await lab.PatchAsync(
            ScimDeviceStorageLab.Device,
            ScimDeviceStorageLab.IdOf(device),
            """{"op":"replace","path":"active","value":true}""");

        // Assert
        Assert.Equal(device.Revision, same.Revision);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_ReferencedApplicationWasDeleted_FindsNoApplication(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var app = await lab.ArrangeAsync(ScimDeviceStorageLab.EndpointApp, TokenApp("controls"));
        await lab.ArrangeAsync(ScimDeviceStorageLab.Device, DeviceWith(app));
        await lab.DeleteAsync(ScimDeviceStorageLab.EndpointApp, app);

        // Act
        var page = await lab.SearchAsync(ScimDeviceStorageLab.EndpointApp, null);

        // Assert
        Assert.Equal(0, page.TotalResults);
        Assert.Empty(page.Resources);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_ControlEndpointsThatDifferOnlyInPathCase_FindsTheExactOne(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var app = await lab.ArrangeAsync(ScimDeviceStorageLab.EndpointApp, TokenApp("controls"));
        AssignControl(lab, "https://services.example/Plant");
        var upper = await lab.ArrangeAsync(ScimDeviceStorageLab.Device, DeviceWith(app));
        AssignControl(lab, "https://services.example/plant");
        await lab.ArrangeAsync(ScimDeviceStorageLab.Device, DeviceWith(app));

        // Act
        var found = await lab.FindAsync(
            ScimDeviceStorageLab.Device,
            Applications + ":deviceControlEnterpriseEndpoint eq \"https://services.example/Plant\"");

        // Assert
        Assert.Equal([upper], found);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_OneEndpointForBothRoles_StoresItForBoth(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var app = await lab.ArrangeAsync(ScimDeviceStorageLab.EndpointApp, TokenApp("controls"));
        var routes = lab.Routes ?? throw new InvalidOperationException("The lab has no routing.");
        routes.Assign = _ => new ScimEnterpriseEndpoints(
            "https://services.example/one",
            "https://services.example/one");

        // Act
        var device = await lab.CreateAsync(ScimDeviceStorageLab.Device, DeviceWith(app));

        // Assert
        var stored = device.Resource.GetProperty(Applications);
        Assert.Equal(
            ("https://services.example/one", "https://services.example/one"),
            (stored
                .GetProperty("deviceControlEnterpriseEndpoint")
                .GetString(), stored
                .GetProperty("telemetryEnterpriseEndpoint")
                .GetString()));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_ServiceAssignmentChanged_StoresTheNewEndpointUnderANewRevision(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var app = await lab.ArrangeAsync(ScimDeviceStorageLab.EndpointApp, TokenApp("controls"));
        var device = await lab.CreateAsync(ScimDeviceStorageLab.Device, DeviceWith(app));
        AssignControl(lab, "https://services.example/moved");

        // Act
        var updated = await lab.ReplaceAsync(
            ScimDeviceStorageLab.Device,
            ScimDeviceStorageLab.IdOf(device),
            DeviceWith(app));

        // Assert
        Assert.Equal(device.Revision + 1, updated.Revision);
        Assert.Equal(
            "https://services.example/moved",
            updated
                .Resource
                .GetProperty(Applications)
                .GetProperty("deviceControlEnterpriseEndpoint")
                .GetString());
    }

    [Theory]
    [DatabaseLines("")]
    [DatabaseLines("not a url")]
    public async Task CreateAsync_AssignmentWithoutAUsableEndpoint_Throws503AndStoresNothing(
        int databaseLevel,
        int efLevel,
        string endpoint
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var app = await lab.ArrangeAsync(ScimDeviceStorageLab.EndpointApp, TokenApp("controls"));
        var routes = lab.Routes ?? throw new InvalidOperationException("The lab has no routing.");
        routes.Assign = _ => endpoint.Length == 0
            ? null
            : new ScimEnterpriseEndpoints(endpoint);

        // Act
        var failure = await Record.ExceptionAsync(() => lab.CreateAsync(ScimDeviceStorageLab.Device, DeviceWith(app)));

        // Assert
        await AssertRefusedDeviceAsync(lab, failure);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_HostWithoutServiceRouting_Throws503AndStoresNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, false);
        var app = await lab.ArrangeAsync(ScimDeviceStorageLab.EndpointApp, TokenApp("controls"));

        // Act
        var failure = await Record.ExceptionAsync(() => lab.CreateAsync(ScimDeviceStorageLab.Device, DeviceWith(app)));

        // Assert
        await AssertRefusedDeviceAsync(lab, failure);
    }

    private static void AssignControl(
        ScimDeviceStorageLab lab,
        string endpoint
    )
    {
        var routes = lab.Routes ?? throw new InvalidOperationException("The lab has no routing.");
        routes.Assign = _ => new ScimEnterpriseEndpoints(endpoint);
    }

    /// <summary>Checks the refusal and that only the endpoint app and its journal entry exist.</summary>
    private static async Task AssertRefusedDeviceAsync(
        ScimDeviceStorageLab lab,
        Exception? failure
    )
    {
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);

        Assert.Equal(1, await lab.CountAsync<ScimResourceRecord>());
        Assert.Equal(1, await lab.CountAsync<ScimJournalEntry>());
    }

    private static string TokenApp(
        string name
    ) => $$"""
        {"schemas":["{{ScimSchemaUris.EndpointApp}}"],"applicationName":"{{name}}","applicationType":"deviceControl"}
        """;

    private static string PlainDevice() => $$"""{"schemas":["{{ScimSchemaUris.Device}}"],"active":true}""";

    private static string DeviceWith(
        params string[] apps
    )
    {
        var values = string.Join(',', apps.Select(id => "{\"value\":\"" + id + "\"}"));

        return $$$"""
            {"schemas":["{{{ScimSchemaUris.Device}}}","{{{Applications}}}"],"active":true,
             "{{{Applications}}}":{"applications":[{{{values}}}]}}
            """;
    }
}
