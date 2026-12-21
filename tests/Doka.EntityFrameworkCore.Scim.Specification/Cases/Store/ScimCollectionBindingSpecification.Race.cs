namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimCollectionBindingSpecification<TServer>
{
    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task CreateAsync_LastWitnessDeletedAndRemountedWhileTheWriterHoldsIt_KeepsTheTypeAtOneEndpoint(
        int databaseLevel,
        int efLevel,
        bool users
    )
    {
        // Arrange
        await using var binding = await CollectionBinding.StartAsync(Server, databaseLevel, efLevel, users);
        var witness = await binding.CreateOnlyAsync(TestCancellationToken);
        var gate = new ScimDecisionGate();
        var hold = new ScimCommandHold(
            command => ScimDecisionGate.IsStatement(command, "INSERT", "ScimResources"),
            gate,
            binding.HasLockingReads);

        await using var writer = binding.Open(hold);
        await using var remounter = binding.Open();

        hold.Start();
        var write = binding.CreateAsync(
            writer,
            ScimCollectionBindingValues.CollectionBinding.Moving,
            binding.Left,
            TestCancellationToken);

        await hold.Holding.WaitAsync(TestCancellationToken);

        // Act
        var remounting = binding.RemountAsync(remounter, witness, TestCancellationToken);
        var remount = Record
            .ExceptionAsync(() => remounting)
            .AsTask();

        await ScimLockWait.BlockedOrDoneAsync(binding.Observer, remount, TestCancellationToken);

        gate.Reach();
        var errors = new[] { await Record.ExceptionAsync(() => write), await remount };

        // Assert
        // WHY: The remount waits on the witness while it already holds its journal rows, which the writer needs
        // next; InnoDB then ends one of the two as a deadlock and the store answers it as busy. Either way the type
        // must stay at one endpoint.
        Assert.All(
            errors
                .OfType<Exception>()
                .ToArray(),
            error => Assert.Equal(
                503,
                Assert.IsType<ScimProtocolException>(error, exactMatch: false)
                    .Status));

        Assert.Single(
            await binding.EndpointsAsync(ScimCollectionBindingValues.CollectionBinding.Moving, TestCancellationToken));
    }
}
