namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimEntraUniquenessSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task QueueAsync_TransientFailureBeforeTheCommitOfTheQueuedWrite_CompletesAsCreatedOnce(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var failure = new ScimFirstCommandFailure(IsResourceInsert, () => new ScimTransientFailure()) { Armed = false };
        await using var host = await ScimEntraRuleHost.StartAsync(
            options =>
            {
                database.UseHost(options);
                options.ReplaceService<IExecutionStrategyFactory, ScimRetryingExecutionStrategyFactory>();
                options.AddInterceptors(failure);
            },
            ScimEntraRuleHost.Setup.QueuedWrites,
            cancellationToken);

        failure.Armed = true;

        // Act
        var queued = await host.QueueAsync(
            HttpMethod.Post,
            "Groups",
            ScimEntraRuleHost.Group("Crew"),
            Source,
            cancellationToken);

        var created = await host.CompletionAsync(queued, Source, cancellationToken);

        // Assert
        failure.Armed = false;
        AssertStatus("201", created);
        Assert.Equal(2, failure.Matches);
        Assert.Same(failure.Contexts[0], failure.Contexts[1]);
        Assert.Equal(1, await CountAsync(host, "Groups", Source, cancellationToken));
    }

    private static bool IsResourceInsert(
        string command
    ) => command.Contains("INSERT", StringComparison.OrdinalIgnoreCase)
        && command.Contains("ScimResources", StringComparison.Ordinal);
}
