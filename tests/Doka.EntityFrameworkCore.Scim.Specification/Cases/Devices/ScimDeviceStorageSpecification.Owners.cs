namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimDeviceStorageSpecification<TServer>
{
    private const string OpaqueId = "plant 7 % collector";
    private const string Peer = "peer.example";

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_ActorNamedOnlyInTheDeviceBody_FindsNoDevice(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var device = await lab.ArrangeAsync(
            ScimDeviceStorageLab.Device,
            $$"""
            {"schemas":["{{ScimSchemaUris.Device}}"],"active":true,"displayName":"{{Peer}}","externalId":"{{Peer}}"}
            """);

        // Act
        var found = await lab.ReadAsAsync(Peer, ScimDeviceStorageLab.Device, device);

        // Assert
        Assert.Null(found);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_ActorNamedOnlyInTheAppBody_FindsNoApp(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var app = await lab.ArrangeAsync(
            ScimDeviceStorageLab.EndpointApp,
            $$$"""
            {"schemas":["{{{ScimSchemaUris.EndpointApp}}}"],"applicationName":"{{{Peer}}}","externalId":"{{{Peer}}}",
             "applicationType":"telemetry","certificateInfo":{"subjectName":"{{{Peer}}}"}}
            """);

        // Act
        var found = await lab.ReadAsAsync(Peer, ScimDeviceStorageLab.EndpointApp, app);

        // Assert
        Assert.Null(found);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_DeviceReferencesAnAppOfAnotherCreator_Throws400AndStoresNoDevice(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var app = await lab.ArrangeAsync(ScimDeviceStorageLab.EndpointApp, TokenApp("controls"));

        // Act
        var failure = await Record.ExceptionAsync(() => lab.CreateAsAsync(
            Peer,
            ScimDeviceStorageLab.Device,
            DeviceWith(app)));

        // Assert
        Assert.Equal(
            400,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);

        Assert.Equal(1, await lab.CountAsync<ScimResourceRecord>());
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_DeviceReaderWithoutAnAppGrant_FindsTheDeviceButNotItsApp(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var app = await lab.ArrangeAsync(ScimDeviceStorageLab.EndpointApp, TokenApp("controls"));
        var device = await lab.ArrangeAsync(ScimDeviceStorageLab.Device, DeviceWith(app));
        await lab.GrantReadAsync(Peer, ScimDeviceStorageLab.Device, device);

        // Act
        var found = await lab.ReadAsAsync(Peer, ScimDeviceStorageLab.EndpointApp, app);

        // Assert
        Assert.Null(found);
        Assert.NotNull(await lab.ReadAsAsync(Peer, ScimDeviceStorageLab.Device, device));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_OpaqueIdAfterTheHostSwitchedToUuids_KeepsTheOldAppUsable(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        lab.Trust.Ids = new ScimResourceIdAllocator((_, _, _) => OpaqueId, (_, _) => true);
        var old = await lab.ArrangeAsync(ScimDeviceStorageLab.EndpointApp, TokenApp("old"));
        lab.Trust.Ids = ScimResourceIdAllocator.Default;

        // Act
        var patched = await lab.PatchAsync(
            ScimDeviceStorageLab.EndpointApp,
            old,
            """{"op":"replace","path":"applicationName","value":"renamed"}""");

        // Assert
        Assert.Equal((OpaqueId, OpaqueId), (old, ScimDeviceStorageLab.IdOf(patched)));
        Assert.Equal(patched.Revision, (await lab.ReadAsync(ScimDeviceStorageLab.EndpointApp, old)).Revision);
        Assert.True(Guid.TryParse(await lab.ArrangeAsync(ScimDeviceStorageLab.EndpointApp, TokenApp("next")), out _));
        await lab.DeleteAsync(ScimDeviceStorageLab.EndpointApp, old);
        Assert.Null(await lab.ReadAsAsync(ScimDeviceStorageLab.Scope.ActorId, ScimDeviceStorageLab.EndpointApp, old));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_ReferenceRemovedDuringAnotherWrite_AppliesBothChanges(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var app = await lab.ArrangeAsync(ScimDeviceStorageLab.EndpointApp, TokenApp("controls"));
        var kept = await lab.ArrangeAsync(ScimDeviceStorageLab.EndpointApp, TokenApp("kept"));
        var device = await lab.CreateAsync(ScimDeviceStorageLab.Device, DeviceWith(app, kept));
        var id = ScimDeviceStorageLab.IdOf(device);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var decoupling = WriteAfterAsync(
            lab,
            start.Task,
            id,
            $$"""{"op":"remove","path":"{{Applications}}:applications[value eq \"{{app}}\"]"}""");

        var deactivation = WriteAfterAsync(lab, start.Task, id, """{"op":"replace","path":"active","value":false}""");

        // Act
        start.SetResult();
        await Task.WhenAll(decoupling, deactivation);

        // Assert
        var stored = await lab.ReadAsync(ScimDeviceStorageLab.Device, id);
        Assert.Equal(device.Revision + 2, stored.Revision);
        Assert.Equal(
            kept,
            Assert
                .Single(
                    stored
                        .Resource
                        .GetProperty(Applications)
                        .GetProperty("applications")
                        .EnumerateArray())
                .GetProperty("value")
                .GetString());

        Assert.False(
            stored
                .Resource
                .GetProperty("active")
                .GetBoolean());
    }

    private static async Task WriteAfterAsync(
        ScimDeviceStorageLab lab,
        Task start,
        string id,
        string operation
    )
    {
        await start;
        await lab.PatchAsync(ScimDeviceStorageLab.Device, id, operation);
    }
}
