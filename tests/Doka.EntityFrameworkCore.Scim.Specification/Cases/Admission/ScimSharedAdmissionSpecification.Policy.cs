using Doka.Scim.Protocol.Admission;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimSharedAdmissionSpecification<TServer>
{
    private const int DefaultCapacity = 32;

    [Theory]
    [DatabaseLines]
    public async Task TryEnterAsync_NoConfiguredPolicy_AdmitsThirtyTwoEntriesAndRejectsTheNext(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var node = BuildNode(database);
        await CreateSchemaAsync(node, cancellationToken);
        var coordinator = node.GetRequiredService<EfScimAdmissionCoordinator<Context>>();
        List<IScimAdmissionLease> admitted = [];

        // Act
        for (var entry = 0; entry < DefaultCapacity; entry++)
        {
            admitted.Add(await coordinator.EnterAsync(ScimAdmissionUse.Request, cancellationToken));
        }

        var next = await coordinator.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        await admitted[0]
            .DisposeAsync();

        await using var afterRelease = await coordinator.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);

        // Assert
        Assert.Null(next);
        Assert.NotNull(afterRelease);
        Assert.Equal(DefaultCapacity, (await coordinator.GetOutstandingAsync(cancellationToken)).Length);
    }

    [Theory]
    [DatabaseLines("capacity", 0)]
    [DatabaseLines("capacity", -1)]
    [DatabaseLines("queue", 0)]
    [DatabaseLines("queue", -1)]
    [DatabaseLines("wait", 0)]
    [DatabaseLines("wait", -1)]
    public async Task ConfigureAsync_ValueOutsideItsRange_ThrowsAndKeepsTheConfiguredPolicy(
        int databaseLevel,
        int efLevel,
        string setting,
        int value
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var node = BuildNode(database);
        await CreateSchemaAsync(node, cancellationToken);
        var coordinator = node.GetRequiredService<EfScimAdmissionCoordinator<Context>>();
        await coordinator.ConfigureAsync(new ScimAdmissionOptions { Capacity = 1 }, cancellationToken);
        var invalid = setting switch
        {
            "capacity" => new ScimAdmissionOptions { Capacity = value },
            "queue" => new ScimAdmissionOptions
            {
                AllowWaiting = true,
                QueueCapacity = value,
            },
            _ => new ScimAdmissionOptions { MaximumWait = TimeSpan.FromSeconds(value) },
        };

        // Act
        var error = await Record.ExceptionAsync(() => coordinator.ConfigureAsync(invalid, cancellationToken));
        await using var first = await coordinator.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        var second = await coordinator.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.NotNull(first);
        Assert.Null(second);
    }
}
