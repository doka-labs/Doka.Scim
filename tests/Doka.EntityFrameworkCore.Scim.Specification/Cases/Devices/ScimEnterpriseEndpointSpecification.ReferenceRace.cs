namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimEnterpriseEndpointSpecification<TServer>
{
    // WHY: The deletion of a restricted app checks the device references, and a device write adds one after reading
    // the app; neither writes a row the other reads. The device write is held at its first insert after its checks,
    // so the deletion decides while the reference is still uncommitted.
    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_RestrictedAppRacingADeviceThatReferencesIt_RejectsTheDeletion(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ReferenceHost.OpenAsync(database, false, connected: false, cancellationToken);
        var gate = new ScimDecisionGate();
        var hold = new ScimCommandHold(
            command => ScimDecisionGate.IsStatement(command, "INSERT", "ScimResources"),
            gate,
            ScimDecisionGate.HasLockingReads(database));

        await using var lab = await ScimReferenceDeletionLab.StartAsync(
            builder =>
            {
                host.Configure(builder);
                builder.AddInterceptors(gate, hold);
            },
            false,
            cancellationToken);

        lab.Restrict();
        var app = await lab.CreateAppAsync();
        hold.Start();
        var device = lab.CreateDeviceInOwnScopeAsync(app);
        await Task
            .WhenAny(hold.Holding, device)
            .WaitAsync(cancellationToken);

        if (!hold.Holding.IsCompleted)
        {
            await device;
            throw new InvalidOperationException("The device write ended before its first insert.");
        }

        // Act
        var deletion = lab.AttemptDeleteAsync(app);
        await ScimLockWait.BlockedOrDoneAsync(lab.Observer, deletion, cancellationToken);
        gate.Reach();
        var created = await device;
        var status = await deletion;

        // Assert
        Assert.Equal(409, status);
        Assert.Equal([app], ScimReferenceDeletionLab.Applications(await lab.ReadDeviceAsync(lab.Type, created)));
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_AuthorizedCleanupRacingADeviceThatReferencesTheApp_LeavesNoReference(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ReferenceHost.OpenAsync(database, false, connected: false, cancellationToken);
        var gate = new ScimDecisionGate();
        var hold = new ScimCommandHold(
            command => ScimDecisionGate.IsStatement(command, "INSERT", "ScimResources"),
            gate,
            ScimDecisionGate.HasLockingReads(database));

        await using var lab = await ScimReferenceDeletionLab.StartAsync(
            builder =>
            {
                host.Configure(builder);
                builder.AddInterceptors(gate, hold);
            },
            false,
            cancellationToken);

        lab.Clean();
        lab.AuthorizeCleanup();
        var app = await lab.CreateAppAsync();
        hold.Start();
        var device = lab.CreateDeviceInOwnScopeAsync(app, lab.B);
        await Task
            .WhenAny(hold.Holding, device)
            .WaitAsync(cancellationToken);

        if (!hold.Holding.IsCompleted)
        {
            await device;
            throw new InvalidOperationException("The device write ended before its first insert.");
        }

        // Act
        var deletion = lab.AttemptDeleteAsync(app);
        await ScimLockWait.BlockedOrDoneAsync(lab.Observer, deletion, cancellationToken);
        gate.Reach();
        var created = await device;
        var status = await deletion;

        // Assert
        Assert.Equal(204, status);
        Assert.Equal([lab.B], ScimReferenceDeletionLab.Applications(await lab.ReadDeviceAsync(lab.Type, created)));
    }
}
