using Doka.Scim.Protocol.Importing;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>A file run whose changes reach a target through the durable delivery of the store.</summary>
public abstract partial class ScimFileChannelSpecification<TServer>
{
    private static ScimDeliveryProfile Delivery => ScimFileChannelValues.Delivery;

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ChannelWithADeliveryTarget_DeliversTheCreatedUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken, delivery: Delivery);
        var target = new FileTarget();
        var report = await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna")]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Act
        var progress = await lab.DispatchAsync(Delivery, target, cancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
        Assert.Equal([(Id(report, 1), "anna", true)], target.Effects);
        Assert.Equal(ScimDeliveryProgress.Idle, await lab.DispatchAsync(Delivery, target, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_UserMissingInTheNextFile_DeliversTheDeactivation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken, delivery: Delivery);
        var target = new FileTarget();
        var first = await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna"), User(2, "1002", "ben")]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        await lab.DispatchAsync(Delivery, target, cancellationToken);
        await lab.DispatchAsync(Delivery, target, cancellationToken);
        target.Effects.Clear();
        await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna")]),
            ScimSourceSyncMode.Complete,
            cancellationToken,
            Definition(minimum: 1, share: 1));

        // Act
        var progress = await lab.DispatchAsync(Delivery, target, cancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
        Assert.Equal([(Id(first, 2), "ben", false)], target.Effects);
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_UnchangedFile_StoresNoFurtherDelivery(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken, delivery: Delivery);
        var target = new FileTarget();
        var file = Snapshot([User(1, "1001", "anna")]);
        await RunAsync(lab, file, ScimSourceSyncMode.Complete, cancellationToken);
        await lab.DispatchAsync(Delivery, target, cancellationToken);
        await RunAsync(lab, file, ScimSourceSyncMode.Complete, cancellationToken);

        // Act
        var progress = await lab.DispatchAsync(Delivery, target, cancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Idle, progress);
        Assert.Single(target.Effects);
    }

    /// <summary>Records the user name and the status of every delivered account.</summary>
    private sealed class FileTarget : IScimTargetReceiver
    {
        internal List<(string Id, string? UserName, bool? Active)> Effects { get; } = [];

        public bool CanRepeatUnknown => true;

        public Task<bool> IsAuthorizedAsync(
            ScimTargetOperation operation,
            IReadOnlyList<string> fields,
            CancellationToken cancellationToken
        ) => Task.FromResult(operation is { Tenant: "tenant", Source: "inventory", Target: "app" });

        public Task<ScimTargetResult> DeliverAsync(
            ScimTargetOperation operation,
            JsonElement values,
            CancellationToken cancellationToken
        )
        {
            Effects.Add(
                (operation.ResourceId, values
                    .GetProperty(ScimIdentitySchemas.User.Id + ":userName")
                    .GetString(), values
                    .GetProperty(ScimIdentitySchemas.User.Id + ":active")
                    .GetBoolean()));

            return Task.FromResult(new ScimTargetResult(ScimTargetOutcome.Confirmed));
        }
    }
}
